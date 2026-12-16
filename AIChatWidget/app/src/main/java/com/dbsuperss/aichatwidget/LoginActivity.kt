package com.dbsuperss.aichatwidget

import android.annotation.SuppressLint
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.webkit.CookieManager
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Toast

/**
 * 공식 웹사이트에 직접 로그인하는 화면.
 * 비밀번호는 앱이 보지 않고, 로그인 후 생긴 세션 쿠키만 이 폰 안에 남는다.
 */
class LoginActivity : Activity() {
    private lateinit var agent: Agent
    private var done = false

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        setTheme(Store(this).theme.screen)
        super.onCreate(savedInstanceState)
        agent = Agent.valueOf(intent.getStringExtra(EXTRA_AGENT)!!)
        title = "${agent.label} 로그인"
        val web = WebView(this)
        web.fitsSystemWindows = true
        setContentView(web)
        CookieManager.getInstance().setAcceptCookie(true)
        CookieManager.getInstance().setAcceptThirdPartyCookies(web, true)
        web.settings.javaScriptEnabled = true
        web.settings.domStorageEnabled = true
        web.webViewClient = object : WebViewClient() {
            override fun onPageFinished(view: WebView, url: String) = check()
            override fun doUpdateVisitedHistory(view: WebView, url: String, isReload: Boolean) = check()
        }
        // 화면 전환 없이 로그인되는 경우도 있어 주기적으로도 확인
        val ticker = object : Runnable {
            override fun run() {
                check()
                if (!done) web.postDelayed(this, 2_000)
            }
        }
        web.postDelayed(ticker, 2_000)
        Toast.makeText(this, "이메일로 로그인하세요. (Google 버튼은 앱 안에서 막힐 수 있어요)", Toast.LENGTH_LONG).show()
        web.loadUrl(agent.loginUrl)
    }

    private fun check() {
        if (done) return
        CookieManager.getInstance().flush()
        if (Http(this).hasCookie(agent.origin, agent.sessionCookie)) {
            done = true
            Store(this).clearSession(agent)
            Toast.makeText(this, "${agent.label} 로그인 완료", Toast.LENGTH_SHORT).show()
            ChatWorker.refresh(this, agent)
            finish()
        }
    }

    companion object {
        private const val EXTRA_AGENT = "agent"
        fun intent(context: Context, agent: Agent): Intent =
            Intent(context, LoginActivity::class.java).putExtra(EXTRA_AGENT, agent.name)
    }
}
