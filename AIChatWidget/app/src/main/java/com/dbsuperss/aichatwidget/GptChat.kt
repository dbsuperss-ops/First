package com.dbsuperss.aichatwidget

import android.annotation.SuppressLint
import android.content.Context
import android.os.Handler
import android.os.Looper
import android.view.View
import android.webkit.JavascriptInterface
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import org.json.JSONObject
import java.util.UUID
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit

/**
 * ChatGPT 일반 대화(에이전트가 아닌 보통 채팅). 토론에서 ChatGPT 토론자로 쓴다.
 *
 * chatgpt.com의 대화 API는 봇 방지 검사(작업 증명·Turnstile)를 요구해서 직접 부르기 어렵다.
 * 그래서 화면에 보이지 않는 WebView로 임시 채팅(기록이 남지 않음)을 열고,
 * 사람이 하듯 입력창에 글을 넣고 보내기를 누른 뒤 답이 다 나오면 읽어 온다.
 * 사이트 화면 구조가 바뀌면 깨질 수 있다.
 */
object GptChat {
    private const val URL = "https://chatgpt.com/?temporary-chat=true"
    private val main = Handler(Looper.getMainLooper())
    private var web: WebView? = null
    private val pending = HashMap<String, CompletableFuture<Pair<Boolean, String>>>()
    /** 질문별 진행 상황 알림(어디서 멈췄는지 상태 문구로 보이게) */
    private val progress = HashMap<String, (String) -> Unit>()
    /** 스크립트가 페이지에서 돌기 시작한 질문 */
    private val started = HashSet<String>()

    private object Bridge {
        @JavascriptInterface
        fun done(id: String, ok: Boolean, text: String) {
            synchronized(pending) { progress.remove(id); started.remove(id); pending.remove(id) }?.complete(ok to text)
        }

        @JavascriptInterface
        fun stage(id: String, text: String) {
            val report = synchronized(pending) { started += id; progress[id] }
            runCatching { report?.invoke(text) }
        }
    }

    /**
     * 화면에 붙어 있지 않은 WebView는 '보이지 않는 탭'으로 취급돼 화면 갱신(requestAnimationFrame)이 멈추고,
     * ChatGPT 화면이 입력을 받지 않거나 답을 그리지 않는다. 페이지가 시작될 때 보이는 탭인 척하게 한다.
     */
    private val SHIM = """
        (function(){
          if (window.__doetsShim) return; window.__doetsShim = true;
          try {
            Object.defineProperty(document, 'visibilityState', {get: function(){ return 'visible'; }});
            Object.defineProperty(document, 'hidden', {get: function(){ return false; }});
            document.hasFocus = function(){ return true; };
          } catch (e) {}
          var raf = window.requestAnimationFrame && window.requestAnimationFrame.bind(window);
          var caf = window.cancelAnimationFrame && window.cancelAnimationFrame.bind(window);
          var n = 0, jobs = {};
          window.requestAnimationFrame = function(cb){
            var id = ++n, fired = false;
            function run(t){ if (fired) return; fired = true; delete jobs[id]; cb(t || performance.now()); }
            jobs[id] = {r: raf ? raf(run) : 0, t: setTimeout(run, 32)};
            return id;
          };
          window.cancelAnimationFrame = function(id){
            var j = jobs[id]; if (!j) return; delete jobs[id];
            if (caf) caf(j.r); clearTimeout(j.t);
          };
        })();
    """.trimIndent()

    /** 백그라운드 스레드에서 호출. 질문을 보내고 답을 끝까지 받아 돌려준다. onStage는 진행 상황(입력·보내기·답 기다리기). */
    fun ask(context: Context, prompt: String, timeoutMs: Long = 4 * 60_000L, onStage: (String) -> Unit = {}): String {
        check(Looper.myLooper() != Looper.getMainLooper()) { "GptChat은 백그라운드에서만 호출" }
        val id = UUID.randomUUID().toString()
        val future = CompletableFuture<Pair<Boolean, String>>()
        synchronized(pending) { pending[id] = future; progress[id] = onStage }
        val script = script(id, prompt, timeoutMs)
        main.post { open(context, script, id) }
        // 페이지가 끝내 열리지 않으면(Cloudflare 확인 화면에서 멈춤 등) 5분을 다 기다리지 않는다
        main.postDelayed({
            val stuck = synchronized(pending) { id !in started && pending.containsKey(id) }
            if (stuck) Bridge.done(id, false, "LOAD")
        }, LOAD_LIMIT_MS)
        val (ok, text) = try {
            future.get(timeoutMs + 60_000L, TimeUnit.MILLISECONDS)
        } catch (e: Exception) {
            synchronized(pending) { pending.remove(id); progress.remove(id); started.remove(id) }
            throw IllegalStateException("ChatGPT 화면이 응답하지 않아요.")
        }
        if (ok) return text
        when (text) {
            "LOGIN" -> throw SignInRequired(Agent.DOTS)
            "TIMEOUT" -> throw IllegalStateException("ChatGPT의 답이 너무 오래 걸려요.")
            "LOAD" -> throw IllegalStateException("ChatGPT 화면을 열지 못했어요. 설정에서 ChatGPT에 다시 로그인해 보세요.")
            "CANCELLED" -> throw IllegalStateException("새 질문 때문에 예전 질문을 멈췄어요.")
            else -> throw IllegalStateException("ChatGPT: $text")
        }
    }

    /** 새 임시 채팅을 열고, 페이지가 뜰 때마다 스크립트를 넣는다(같은 페이지에 두 번 들어가도 한 번만 동작). */
    @SuppressLint("SetJavaScriptEnabled")
    private fun open(context: Context, script: String, id: String) {
        // 같은 화면을 새 질문이 쓰므로, 아직 기다리던 예전 질문은 끝낸다(멈춘 라운드의 남은 요청)
        synchronized(pending) {
            val old = pending.filterKeys { it != id }.values.toList()
            pending.keys.retainAll(setOf(id))
            progress.keys.retainAll(setOf(id))
            started.retainAll(setOf(id))
            old
        }.forEach { it.complete(false to "CANCELLED") }
        val view = web ?: WebView(context.applicationContext).also { v ->
            v.settings.javaScriptEnabled = true
            v.settings.domStorageEnabled = true
            v.addJavascriptInterface(Bridge, "DoetsGpt")
            // 붙어 있지 않은 WebView도 화면 크기가 있어야 사이트가 제대로 그려진다
            v.measure(
                View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(1920, View.MeasureSpec.EXACTLY),
            )
            v.layout(0, 0, 1080, 1920)
            if (WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) {
                WebViewCompat.addDocumentStartJavaScript(v, SHIM, setOf("https://chatgpt.com"))
            }
            web = v
        }
        view.onResume()
        view.resumeTimers()
        view.webViewClient = object : WebViewClient() {
            override fun onPageStarted(v: WebView, url: String, favicon: android.graphics.Bitmap?) {
                // 문서 시작 스크립트를 못 쓰는 오래된 WebView: 되도록 일찍 넣는다
                if (!WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) v.evaluateJavascript(SHIM, null)
            }

            override fun onPageFinished(v: WebView, url: String) {
                // Cloudflare 검사 화면이면 통과 후 다시 불린다
                v.evaluateJavascript("document.title.indexOf('Just a moment')<0 && location.host.indexOf('chatgpt.com')>=0") { ok ->
                    if (ok == "true") v.evaluateJavascript(SHIM + "\n" + script, null)
                }
            }
        }
        view.loadUrl(URL)
    }

    private const val LOAD_LIMIT_MS = 75_000L

    private fun script(id: String, prompt: String, limit: Long): String = """
        (function(){
          var ID = ${JSONObject.quote(id)}, P = ${JSONObject.quote(prompt)}, LIMIT = $limit, t0 = Date.now();
          if (window.__doetsAsk === ID) return;
          window.__doetsAsk = ID;
          function q(s){ return document.querySelector(s); }
          function done(ok, text){ DoetsGpt.done(ID, ok, text); }
          function stage(text){ try { DoetsGpt.stage(ID, text); } catch (e) {} }
          function boxText(box){ return (box.tagName === 'TEXTAREA' ? box.value : box.innerText).trim(); }
          stage('화면 여는 중');
          function answers(){ return document.querySelectorAll('[data-message-author-role="assistant"]'); }
          function type(){
            if (location.pathname.indexOf('/auth') === 0 || q('[data-testid="login-button"]')) return done(false, 'LOGIN');
            var box = q('#prompt-textarea');
            if (!box) {
              if (Date.now() - t0 > 45000) return done(false, '입력창을 찾지 못했어요');
              return setTimeout(type, 500);
            }
            stage('질문 넣는 중');
            box.focus();
            if (box.tagName === 'TEXTAREA') {
              Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(box, P);
              box.dispatchEvent(new Event('input', {bubbles: true}));
            } else {
              document.execCommand('selectAll', false);
              document.execCommand('insertText', false, P);
              // 보이지 않는 화면에서는 insertText가 무시되기도 한다: 글을 직접 넣고 편집기에 알린다
              if (!boxText(box)) {
                box.innerHTML = '';
                P.split('\n').forEach(function(line){
                  var p = document.createElement('p');
                  p.textContent = line;
                  box.appendChild(p);
                });
                box.dispatchEvent(new InputEvent('input', {bubbles: true, inputType: 'insertText', data: P}));
              }
            }
            var before = answers().length;
            setTimeout(function(){ send(before, 0); }, 500);
          }
          function send(before, tries){
            var btn = q('[data-testid="send-button"]') || q('#composer-submit-button');
            if (btn && !btn.disabled) {
              stage('답 기다리는 중');
              btn.click();
              return setTimeout(function(){ wait(before, '', Date.now()); }, 1500);
            }
            if (tries === 20) {
              // 보내기 버튼이 안 살아나면 Enter로 보내 본다
              var box = q('#prompt-textarea');
              if (box && boxText(box)) {
                stage('답 기다리는 중');
                box.dispatchEvent(new KeyboardEvent('keydown', {key: 'Enter', code: 'Enter', keyCode: 13, which: 13, bubbles: true}));
                return setTimeout(function(){ wait(before, '', Date.now()); }, 1500);
              }
            }
            if (tries > 40) return done(false, '질문을 넣지 못했어요(보내기 버튼이 켜지지 않음)');
            setTimeout(function(){ send(before, tries + 1); }, 250);
          }
          function wait(before, last, since){
            if (Date.now() - t0 > LIMIT) return done(false, 'TIMEOUT');
            var list = answers();
            var busy = !!q('[data-testid="stop-button"]');
            var text = list.length > before ? list[list.length - 1].innerText.trim() : '';
            if (text !== last || busy) { last = text; since = Date.now(); }
            if (text && !busy && Date.now() - since > 2500) return done(true, text);
            // 보냈는데 40초가 지나도 답이 시작되지 않으면 기다리지 않는다
            if (!text && !busy && Date.now() - since > 40000) return done(false, '보냈지만 답이 시작되지 않았어요');
            setTimeout(function(){ wait(before, last, since); }, 700);
          }
          type();
        })();
    """.trimIndent()
}
