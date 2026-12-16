package com.dbsuperss.aichatwidget

import android.app.Activity
import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.os.Bundle
import android.webkit.CookieManager
import android.widget.Button
import android.widget.TextView
import android.widget.Toast

/** 설정 화면: 두 서비스 로그인/로그아웃, 위젯 추가. */
class MainActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        findViewById<Button>(R.id.login_duet).setOnClickListener { startActivity(LoginActivity.intent(this, Agent.DUET)) }
        findViewById<Button>(R.id.login_dots).setOnClickListener { startActivity(LoginActivity.intent(this, Agent.DOTS)) }
        findViewById<Button>(R.id.logout_duet).setOnClickListener { logout(Agent.DUET) }
        findViewById<Button>(R.id.logout_dots).setOnClickListener { logout(Agent.DOTS) }
        findViewById<Button>(R.id.add_widget).setOnClickListener {
            val manager = AppWidgetManager.getInstance(this)
            if (manager.isRequestPinAppWidgetSupported) {
                manager.requestPinAppWidget(ComponentName(this, ChatWidgetProvider::class.java), null, null)
            } else {
                Toast.makeText(this, "홈 화면을 길게 눌러 위젯 목록에서 추가하세요.", Toast.LENGTH_LONG).show()
            }
        }
    }

    override fun onResume() {
        super.onResume()
        val http = Http(this)
        for ((agent, id) in listOf(Agent.DUET to R.id.state_duet, Agent.DOTS to R.id.state_dots)) {
            val ok = http.hasCookie(agent.origin, agent.sessionCookie)
            findViewById<TextView>(id).text = "${agent.label}: " + if (ok) "로그인됨" else "로그인 필요"
        }
    }

    /** 해당 사이트 쿠키만 만료시킨다. */
    private fun logout(agent: Agent) {
        val cm = CookieManager.getInstance()
        cm.getCookie(agent.origin)?.split(';')?.map { it.substringBefore('=').trim() }?.filter { it.isNotEmpty() }?.forEach { name ->
            val host = agent.origin.removePrefix("https://")
            cm.setCookie(agent.origin, "$name=; Max-Age=0; Path=/")
            cm.setCookie(agent.origin, "$name=; Max-Age=0; Path=/; Domain=.$host")
        }
        cm.flush()
        Store(this).clearSession(agent)
        ChatWidgetProvider.refreshAll(this)
        onResume()
    }
}
