package com.dbsuperss.aichatwidget

import android.content.Context
import android.webkit.CookieManager
import android.webkit.WebSettings
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

class HttpError(val status: Int, val cloudflare: Boolean, message: String) : IOException(message)

/**
 * 로그인 화면(WebView)과 같은 쿠키·User-Agent로 요청을 보낸다.
 * 그래서 별도 API 키 없이, 직접 로그인한 계정으로 동작한다.
 */
class Http(private val context: Context) {
    private val userAgent: String = WebSettings.getDefaultUserAgent(context)
    private val cookies: CookieManager = CookieManager.getInstance()

    /** 내려받기 관리자에 넘길 브라우저 헤더(쿠키, User-Agent). */
    fun browserHeaders(origin: String): Map<String, String> {
        val h = mutableMapOf("User-Agent" to userAgent)
        cookies.getCookie(origin)?.let { h["Cookie"] = it }
        return h
    }

    /** 파일을 multipart로 올린다(로그인한 WebView 안에서). */
    fun upload(url: String, headers: Map<String, String>, file: UploadFile): String {
        val u = URL(url)
        return WebFetch.upload(context, "${u.protocol}://${u.host}", url, headers, file)
    }

    /** 쿠키가 크면 name.0, name.1 처럼 나뉘어 저장되므로 그것도 인정한다. */
    fun hasCookie(url: String, name: String): Boolean =
        cookies.getCookie(url)?.split(';')?.map { it.trim() }
            ?.any { it.startsWith("$name=") || it.startsWith("$name.") } == true

    fun request(
        method: String,
        url: String,
        headers: Map<String, String> = emptyMap(),
        body: String? = null,
        viaBrowser: Boolean = false,
        timeoutSec: Long = 45,
    ): String {
        if (viaBrowser) {
            val u = URL(url)
            return WebFetch.request(context, "${u.protocol}://${u.host}", method, url, headers, body, timeoutSec)
        }
        val conn = URL(url).openConnection() as HttpURLConnection
        try {
            conn.requestMethod = method
            conn.instanceFollowRedirects = false
            conn.connectTimeout = 15_000
            conn.readTimeout = 30_000
            conn.setRequestProperty("User-Agent", userAgent)
            conn.setRequestProperty("Accept", "application/json")
            cookies.getCookie(url)?.let { conn.setRequestProperty("Cookie", it) }
            headers.forEach { (k, v) -> conn.setRequestProperty(k, v) }
            if (body != null) {
                conn.doOutput = true
                conn.setRequestProperty("Content-Type", "application/json")
                conn.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
            }
            val status = conn.responseCode
            // 서버가 세션 쿠키를 갱신하면 WebView 쪽에도 반영
            conn.headerFields.entries
                .filter { it.key.equals("Set-Cookie", ignoreCase = true) }
                .flatMap { it.value }
                .forEach { cookies.setCookie(url, it) }
            val stream = if (status in 200..299) conn.inputStream else conn.errorStream
            val text = stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() } ?: ""
            if (status !in 200..299) {
                val cf = conn.getHeaderField("cf-mitigated") == "challenge"
                throw HttpError(status, cf, "HTTP $status ${URL(url).path}${errorDetail(text)}")
            }
            return text
        } finally {
            conn.disconnect()
            cookies.flush()
        }
    }
}

/** 서버가 보낸 오류 설명을 짧게 뽑는다(원인 파악용). */
fun errorDetail(body: String): String {
    val msg = runCatching {
        val o = org.json.JSONObject(body)
        o.optJSONObject("error")?.optString("message")?.takeIf { it.isNotBlank() }
            ?: o.opt("detail")?.toString()?.takeIf { it.isNotBlank() }
            ?: o.optString("message").takeIf { it.isNotBlank() }
    }.getOrNull() ?: body.trim().take(120).takeIf { it.isNotEmpty() && !it.startsWith("<") }
    return if (msg.isNullOrBlank()) "" else ": " + msg.take(160)
}
