package com.dbsuperss.aichatwidget

import android.app.Activity
import android.content.Intent
import android.content.SharedPreferences
import android.net.Uri
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** 위젯을 누르면 홈 화면 위에 뜨는 작은 대화창. */
class ChatActivity : Activity() {
    private lateinit var store: Store
    private lateinit var list: LinearLayout
    private lateinit var scroll: ScrollView
    private lateinit var status: TextView
    private lateinit var input: EditText
    private lateinit var tabDuet: Button
    private lateinit var tabDots: Button

    private val listener = SharedPreferences.OnSharedPreferenceChangeListener { _, _ -> render() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_chat)
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_VISIBLE or WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)

        store = Store(this)
        list = findViewById(R.id.messages)
        scroll = findViewById(R.id.scroll)
        status = findViewById(R.id.status)
        input = findViewById(R.id.input)
        tabDuet = findViewById(R.id.tab_duet)
        tabDots = findViewById(R.id.tab_dots)

        // 카드 바깥(어두운 부분)을 누르면 닫기
        val root = findViewById<View>(R.id.root)
        root.setOnClickListener { finish() }
        // 키보드가 올라오거나 화면이 작아도 카드 위쪽(전환 버튼)이 잘리지 않도록 대화 목록 높이를 맞춤
        val card = findViewById<View>(R.id.card)
        root.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> fitCard(root, card) }

        tabDuet.setOnClickListener { switchTo(Agent.DUET) }
        tabDots.setOnClickListener { switchTo(Agent.DOTS) }
        findViewById<Button>(R.id.btn_open).setOnClickListener {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(store.openUrl(store.mode))))
        }
        findViewById<Button>(R.id.btn_send).setOnClickListener { send() }
        input.setOnEditorActionListener { _, id, _ -> if (id == EditorInfo.IME_ACTION_SEND) { send(); true } else false }
        status.setOnClickListener {
            if (status.text.contains("로그인")) startActivity(LoginActivity.intent(this, store.mode))
        }
    }

    override fun onResume() {
        super.onResume()
        store.prefs.registerOnSharedPreferenceChangeListener(listener)
        render()
        ChatWorker.refresh(this, store.mode)
    }

    override fun onPause() {
        store.prefs.unregisterOnSharedPreferenceChangeListener(listener)
        super.onPause()
    }

    private fun fitCard(root: View, card: View) {
        val d = resources.displayMetrics.density
        val margin = (16 * d).toInt()
        val others = card.height - scroll.height
        val available = root.height - root.paddingTop - root.paddingBottom - margin - others
        val target = available.coerceIn((80 * d).toInt(), (360 * d).toInt())
        val lp = scroll.layoutParams
        if (others > 0 && lp.height != target) {
            lp.height = target
            scroll.post { scroll.layoutParams = lp; scroll.fullScroll(ScrollView.FOCUS_DOWN) }
        }
    }

    private fun switchTo(agent: Agent) {
        if (store.mode == agent) return
        store.mode = agent
        ChatWidgetProvider.refreshAll(this)
        ChatWorker.refresh(this, agent)
        render()
    }

    private fun send() {
        val text = input.text.toString().trim()
        if (text.isEmpty()) return
        val agent = store.mode
        if (!Http(this).hasCookie(agent.origin, agent.sessionCookie)) {
            startActivity(LoginActivity.intent(this, agent))
            return
        }
        input.setText("")
        ChatWorker.send(this, agent, text)
    }

    private fun render() {
        val mode = store.mode
        tabDuet.isSelected = mode == Agent.DUET
        tabDots.isSelected = mode == Agent.DOTS
        input.hint = "${mode.label}에게 메시지…"
        list.removeAllViews()
        val msgs = store.messages(mode)
        if (msgs.isEmpty()) {
            list.addView(bubble("${mode.label}와의 대화가 여기에 보여요.", mine = false, muted = true))
        }
        msgs.forEach { list.addView(bubble(it.text, it.fromMe, muted = false)) }
        val s = store.status(mode)
        status.text = if (s.contains("로그인")) "$s  (눌러서 로그인)" else s
        status.visibility = if (s.isEmpty()) TextView.GONE else TextView.VISIBLE
        scroll.post { scroll.fullScroll(ScrollView.FOCUS_DOWN) }
    }

    private fun bubble(text: String, mine: Boolean, muted: Boolean): TextView {
        val tv = TextView(this)
        tv.text = text
        tv.setTextIsSelectable(true)
        tv.textSize = 15f
        val pad = (10 * resources.displayMetrics.density).toInt()
        tv.setPadding(pad + 2, pad, pad + 2, pad)
        tv.setBackgroundResource(if (mine) R.drawable.bubble_me else R.drawable.bubble_agent)
        tv.setTextColor(getColor(if (muted) R.color.text_muted else R.color.text_main))
        val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        lp.gravity = if (mine) Gravity.END else Gravity.START
        lp.topMargin = pad / 2
        lp.bottomMargin = pad / 2
        if (mine) lp.marginStart = pad * 4 else lp.marginEnd = pad * 4
        tv.layoutParams = lp
        return tv
    }
}
