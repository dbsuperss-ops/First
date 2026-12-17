package com.dbsuperss.aichatwidget

import android.app.Activity
import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.os.Bundle
import android.view.View
import android.webkit.CookieManager
import android.widget.Button
import android.widget.EditText
import android.widget.TextView
import android.widget.Toast

/** 설정 화면: 계정 로그인, 테마, 위젯 추가, Duet 채널. */
class MainActivity : Activity() {
    private lateinit var store: Store

    override fun onCreate(savedInstanceState: Bundle?) {
        store = Store(this)
        setTheme(store.theme.screen)
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)

        val login = mapOf(Agent.DUET to R.id.login_duet, Agent.DOTS to R.id.login_dots)
        val logout = mapOf(Agent.DUET to R.id.logout_duet, Agent.DOTS to R.id.logout_dots)
        login.forEach { (agent, id) -> findViewById<Button>(id).setOnClickListener { startActivity(LoginActivity.intent(this, agent)) } }
        logout.forEach { (agent, id) -> findViewById<Button>(id).setOnClickListener { logout(agent) } }

        // 테마 고르기: 바로 위젯과 화면에 반영
        val tiles = listOf(
            Triple(UiTheme.REFRACT, R.id.theme_refract, R.id.check_refract),
            Triple(UiTheme.MIDNIGHT, R.id.theme_midnight, R.id.check_midnight),
            Triple(UiTheme.GLASS, R.id.theme_glass, R.id.check_glass),
            Triple(UiTheme.AUTO, R.id.theme_auto, R.id.check_auto),
        )
        for ((theme, id, check) in tiles) {
            findViewById<View>(check).visibility = if (store.theme == theme) View.VISIBLE else View.INVISIBLE
            val tile = findViewById<View>(id)
            tile.isSelected = store.theme == theme
            tile.contentDescription = "${theme.label} 테마"
            tile.setOnClickListener {
                if (store.theme == theme) return@setOnClickListener
                store.theme = theme
                ChatWidgetProvider.refreshAll(this)
                recreate()
            }
            Motion.pressable(tile, depth = 0.96f)
        }

        val channelInput = findViewById<EditText>(R.id.duet_channel)
        channelInput.setText(store.duetManualChannel?.let { "https://claude.ai/duet/$it" } ?: "")
        findViewById<Button>(R.id.save_channel).setOnClickListener {
            val text = channelInput.text.toString().trim()
            val id = Regex("chan_[A-Za-z0-9]+").find(text)?.value
            if (text.isEmpty()) {
                store.duetManualChannel = null
                Toast.makeText(this, "위젯 전용 채널을 자동으로 써요.", Toast.LENGTH_SHORT).show()
            } else if (id == null) {
                Toast.makeText(this, "chan_으로 시작하는 채널 주소를 넣어 주세요.", Toast.LENGTH_LONG).show()
                return@setOnClickListener
            } else {
                store.duetManualChannel = id
                Toast.makeText(this, "Duet 채널을 저장했어요.", Toast.LENGTH_SHORT).show()
            }
            store.setMessages(Agent.DUET, emptyList())
            store.setStatus(Agent.DUET, "")
            ChatWorker.refresh(this, Agent.DUET)
        }
        ChatWorker.schedulePeriodic(this)
        findViewById<Button>(R.id.add_widget).setOnClickListener {
            val manager = AppWidgetManager.getInstance(this)
            if (manager.isRequestPinAppWidgetSupported) {
                manager.requestPinAppWidget(ComponentName(this, ChatWidgetProvider::class.java), null, null)
            } else {
                Toast.makeText(this, "홈 화면을 길게 눌러 위젯 목록에서 추가하세요.", Toast.LENGTH_LONG).show()
            }
        }
        Motion.pressable(
            *(login.values + logout.values + listOf(R.id.save_channel, R.id.add_widget)).map { findViewById<View>(it) }.toTypedArray(),
            depth = 0.94f,
        )
    }

    override fun onResume() {
        super.onResume()
        AppIcons.clear() // 그사이 Claude·ChatGPT 앱을 깔았으면 로고를 다시 찾는다
        ChatWidgetProvider.refreshAll(this)
        val http = Http(this)
        for ((agent, ids) in mapOf(
            Agent.DUET to Triple(R.id.state_duet, R.id.login_duet, R.id.logout_duet),
            Agent.DOTS to Triple(R.id.state_dots, R.id.login_dots, R.id.logout_dots),
        )) {
            val ok = http.hasCookie(agent.origin, agent.sessionCookie)
            findViewById<TextView>(ids.first).text = if (ok) "로그인됨" else "로그인이 필요해요"
            findViewById<View>(ids.second).visibility = if (ok) View.GONE else View.VISIBLE
            findViewById<View>(ids.third).visibility = if (ok) View.VISIBLE else View.GONE
        }
    }

    /** 해당 사이트 쿠키만 만료시킨다. */
    private fun logout(agent: Agent) {
        val cm = CookieManager.getInstance()
        cm.getCookie(agent.origin)?.split(';')?.map { it.substringBefore('=').trim() }?.filter { it.isNotEmpty() }?.forEach { name ->
            val host = agent.origin.removePrefix("https://")
            // __Secure-/__Host- 쿠키는 Secure 속성 없이는 덮어쓸 수 없다
            cm.setCookie(agent.origin, "$name=; Max-Age=0; Path=/; Secure")
            if (!name.startsWith("__Host-")) cm.setCookie(agent.origin, "$name=; Max-Age=0; Path=/; Secure; Domain=.$host")
        }
        cm.flush()
        store.clearSession(agent)
        ChatWidgetProvider.refreshAll(this)
        onResume()
    }
}
