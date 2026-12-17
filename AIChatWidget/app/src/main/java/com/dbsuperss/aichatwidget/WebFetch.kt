package com.dbsuperss.aichatwidget

import android.annotation.SuppressLint
import android.content.Context
import android.os.Handler
import android.os.Looper
import android.webkit.JavascriptInterface
import android.webkit.WebView
import android.webkit.WebViewClient
import org.json.JSONObject
import java.util.UUID
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit

/**
 * 화면에 보이지 않는 WebView 안에서 fetch()로 요청을 보낸다.
 * chatgpt.com은 Cloudflare가 일반 HTTP 요청을 막기 때문에,
 * 로그인할 때 쓴 것과 같은 브라우저(WebView)로 요청해야 통과된다.
 */
object WebFetch {
    private class Res(val status: Int, val cf: Boolean, val body: String)

    private val main = Handler(Looper.getMainLooper())
    private val views = HashMap<String, WebView>()
    private val ready = HashMap<String, CompletableFuture<Unit>>()
    private val pending = ConcurrentHashMap<String, CompletableFuture<Res>>()

    private object Bridge {
        @JavascriptInterface
        fun done(id: String, status: Int, cf: String, body: String) {
            pending.remove(id)?.complete(Res(status, cf == "challenge", body))
        }

        @JavascriptInterface
        fun ready(origin: String, ok: Boolean) {
            if (ok) synchronized(views) { ready[origin] }?.complete(Unit)
        }
    }

    /** 해당 사이트의 가벼운 페이지를 열어 둔 WebView를 준비한다(Cloudflare 검사도 여기서 통과). */
    @SuppressLint("SetJavaScriptEnabled")
    private fun prepare(context: Context, origin: String): CompletableFuture<Unit> = synchronized(views) {
        ready[origin]?.let { if (!it.isCompletedExceptionally) return it }
        val future = CompletableFuture<Unit>()
        ready[origin] = future
        main.post {
            val web = views.getOrPut(origin) {
                WebView(context.applicationContext).apply {
                    settings.javaScriptEnabled = true
                    settings.domStorageEnabled = true
                    addJavascriptInterface(Bridge, "AndroidBridge")
                }
            }
            web.webViewClient = object : WebViewClient() {
                override fun onPageFinished(view: WebView, url: String) {
                    // Cloudflare 검사 화면이면 통과될 때까지 기다림(통과하면 다시 onPageFinished)
                    view.evaluateJavascript(
                        "AndroidBridge.ready(${JSONObject.quote(origin)}, location.origin===${JSONObject.quote(origin)} && document.title.indexOf('Just a moment')<0)",
                        null,
                    )
                }
            }
            web.loadUrl("$origin/robots.txt")
        }
        future
    }

    /** 파일을 FormData로 올린다. 바이트는 base64로 WebView에 넘긴다. */
    fun upload(context: Context, origin: String, url: String, headers: Map<String, String>, file: UploadFile): String {
        val h = JSONObject()
        headers.forEach { (k, v) -> h.put(k, v) }
        val b64 = android.util.Base64.encodeToString(file.bytes, android.util.Base64.NO_WRAP)
        return run(context, origin, url, timeoutSec = 120) { id ->
            """
            (function(){
              var bin = atob(${JSONObject.quote(b64)}); var arr = new Uint8Array(bin.length);
              for (var i = 0; i < bin.length; i++) arr[i] = bin.charCodeAt(i);
              var fd = new FormData();
              fd.append('file', new Blob([arr], {type:${JSONObject.quote(file.mime)}}), ${JSONObject.quote(file.name)});
              fetch(${JSONObject.quote(url)}, {method:'POST', headers:$h, body:fd, credentials:'include'})
              .then(function(r){ return r.text().then(function(t){
                  AndroidBridge.done(${JSONObject.quote(id)}, r.status, r.headers.get('cf-mitigated')||'', t); }); })
              .catch(function(e){ AndroidBridge.done(${JSONObject.quote(id)}, 0, '', String(e)); });
            })();
            """.trimIndent()
        }
    }

    /** 백그라운드 스레드에서 호출. 성공하면 응답 본문, 실패하면 HttpError. */
    fun request(context: Context, origin: String, method: String, url: String, headers: Map<String, String>, body: String?, timeoutSec: Long = 45): String {
        val h = JSONObject()
        headers.forEach { (k, v) -> h.put(k, v) }
        if (body != null) h.put("Content-Type", "application/json")
        return run(context, origin, url, timeoutSec) { id ->
            """
            (function(){
              fetch(${JSONObject.quote(url)}, {method:${JSONObject.quote(method)}, headers:$h,
                    body:${if (body == null) "undefined" else JSONObject.quote(body)}, credentials:'include'})
              .then(function(r){ return r.text().then(function(t){
                  AndroidBridge.done(${JSONObject.quote(id)}, r.status, r.headers.get('cf-mitigated')||'', t); }); })
              .catch(function(e){ AndroidBridge.done(${JSONObject.quote(id)}, 0, '', String(e)); });
            })();
            """.trimIndent()
        }
    }

    private fun run(context: Context, origin: String, url: String, timeoutSec: Long = 45, script: (String) -> String): String {
        check(Looper.myLooper() != Looper.getMainLooper()) { "WebFetch는 백그라운드에서만 호출" }
        try {
            prepare(context, origin).get(30, TimeUnit.SECONDS)
        } catch (e: Exception) {
            synchronized(views) { ready.remove(origin) }
            throw HttpError(0, false, "연결이 느리거나 끊겼어요")
        }
        val id = UUID.randomUUID().toString()
        val future = CompletableFuture<Res>()
        pending[id] = future
        val js = script(id)
        main.post { views[origin]?.evaluateJavascript(js, null) }
        val res = try {
            future.get(timeoutSec, TimeUnit.SECONDS)
        } catch (e: Exception) {
            pending.remove(id)
            throw HttpError(0, false, "응답 시간 초과")
        }
        if (res.status == 0) throw HttpError(0, false, "연결 실패: ${res.body.take(120)}")
        if (res.status !in 200..299) {
            // 검사 화면이 다시 뜬 경우 다음 요청 때 페이지를 새로 열도록
            if (res.cf) synchronized(views) { ready.remove(origin) }
            throw HttpError(res.status, res.cf, "HTTP ${res.status} ${java.net.URL(url).path}${errorDetail(res.body)}")
        }
        return res.body
    }
}
