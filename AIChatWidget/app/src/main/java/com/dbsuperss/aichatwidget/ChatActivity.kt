package com.dbsuperss.aichatwidget

import android.animation.ObjectAnimator
import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.app.Activity
import android.content.Intent
import android.content.SharedPreferences
import android.net.Uri
import android.os.Bundle
import android.provider.OpenableColumns
import android.view.MotionEvent
import android.view.VelocityTracker
import android.view.View
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.ImageButton
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import androidx.dynamicanimation.animation.DynamicAnimation
import androidx.dynamicanimation.animation.SpringForce

/** 위젯을 누르면 홈 화면 위에 뜨는 대화창. 손끝에 스프링으로 반응한다. */
class ChatActivity : Activity() {
    private lateinit var store: Store
    private lateinit var root: View
    private lateinit var card: View
    private lateinit var list: LinearLayout
    private lateinit var scroll: ScrollView
    private lateinit var status: TextView
    private lateinit var input: EditText
    private lateinit var tabDuet: TextView
    private lateinit var tabDots: TextView
    private lateinit var indicator: View
    private lateinit var pendingBox: LinearLayout
    private lateinit var send: ImageButton

    private val pending = ArrayList<Pair<String, Uri>>()
    private val shownIds = HashSet<String>()
    private var shownMode: Agent? = null
    private var pulse: ObjectAnimator? = null
    private var closing = false

    private val listener = SharedPreferences.OnSharedPreferenceChangeListener { _, _ -> render() }

    override fun onCreate(savedInstanceState: Bundle?) {
        store = Store(this)
        setTheme(store.theme.popup)
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_chat)
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_VISIBLE or WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)

        root = findViewById(R.id.root)
        card = findViewById(R.id.card)
        list = findViewById(R.id.messages)
        scroll = findViewById(R.id.scroll)
        status = findViewById(R.id.status)
        input = findViewById(R.id.input)
        tabDuet = findViewById(R.id.tab_duet)
        tabDots = findViewById(R.id.tab_dots)
        indicator = findViewById(R.id.seg_indicator)
        pendingBox = findViewById(R.id.pending_files)
        send = findViewById(R.id.btn_send)

        tabDuet.setOnClickListener { switchTo(Agent.DUET) }
        tabDots.setOnClickListener { switchTo(Agent.DOTS) }
        val open = findViewById<ImageButton>(R.id.btn_open)
        open.setOnClickListener { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(store.openUrl(store.mode)))) }
        val attach = findViewById<ImageButton>(R.id.btn_attach)
        attach.setOnClickListener { pickFile() }
        send.setOnClickListener { send() }
        input.setOnEditorActionListener { _, id, _ -> if (id == EditorInfo.IME_ACTION_SEND) { send(); true } else false }
        status.setOnClickListener {
            if (status.text.contains("로그인")) startActivity(LoginActivity.intent(this, store.mode))
        }
        Motion.pressable(tabDuet, tabDots, depth = 0.95f)
        Motion.pressable(open, attach, send, depth = 0.86f)

        root.setOnClickListener { dismiss() }
        root.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> fitCard() }
        setupDrag(findViewById(R.id.handle))

        // 세그먼트 크기가 정해지면 선택 표시를 제자리에
        findViewById<View>(R.id.segment).addOnLayoutChangeListener { _, l, _, r, _, ol, _, or, _ ->
            if (r - l != or - ol) placeIndicator(animate = false)
        }

        // 아래에서 통통 튀어 오르며 등장
        if (savedInstanceState == null && Motion.enabled()) {
            card.translationY = 900f * resources.displayMetrics.density / 2.6f
            card.post { Motion.spring(card, DynamicAnimation.TRANSLATION_Y, 0f, 500f, 0.72f) }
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

    @Deprecated("Deprecated in Java")
    override fun onBackPressed() = dismiss()

    // ---------- 물리: 끌어내려 닫기 ----------

    @SuppressLint("ClickableViewAccessibility")
    private fun setupDrag(handle: View) {
        var startY = 0f
        var tracker: VelocityTracker? = null
        handle.setOnTouchListener { _, e ->
            when (e.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    startY = e.rawY - card.translationY
                    tracker = VelocityTracker.obtain().also { it.addMovement(e) }
                }
                MotionEvent.ACTION_MOVE -> {
                    tracker?.addMovement(e)
                    val dy = e.rawY - startY
                    // 위로는 고무줄처럼 조금만 늘어난다
                    card.translationY = if (dy >= 0) dy else dy * 0.18f
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    tracker?.addMovement(e)
                    tracker?.computeCurrentVelocity(1000)
                    val vy = tracker?.yVelocity ?: 0f
                    tracker?.recycle()
                    tracker = null
                    if (card.translationY > card.height * 0.28f || vy > 1800f) dismiss(vy)
                    else Motion.spring(card, DynamicAnimation.TRANSLATION_Y, 0f, SpringForce.STIFFNESS_MEDIUM, 0.55f, vy)
                }
            }
            true
        }
    }

    private fun dismiss(velocity: Float = 0f) {
        if (closing) return
        closing = true
        if (!Motion.enabled()) {
            finish()
            return
        }
        Motion.spring(card, DynamicAnimation.TRANSLATION_Y, card.height + 200f, 700f, SpringForce.DAMPING_RATIO_NO_BOUNCY, velocity) {
            finish()
            @Suppress("DEPRECATION")
            overridePendingTransition(0, 0)
        }
        root.animate().alpha(0f).setDuration(180).start()
    }

    /** 키보드가 올라와도 카드 위쪽(전환 버튼)이 잘리지 않도록 대화 목록 높이를 맞춘다. */
    private fun fitCard() {
        val d = resources.displayMetrics.density
        val others = card.height - scroll.height
        val available = root.height - root.paddingTop - root.paddingBottom - (16 * d).toInt() - others
        val target = available.coerceIn((80 * d).toInt(), (380 * d).toInt())
        val lp = scroll.layoutParams
        if (others > 0 && lp.height != target) {
            lp.height = target
            scroll.post { scroll.layoutParams = lp; scroll.fullScroll(ScrollView.FOCUS_DOWN) }
        }
    }

    // ---------- 전환 ----------

    private fun placeIndicator(animate: Boolean) {
        val tab = if (store.mode == Agent.DUET) tabDuet else tabDots
        if (tab.width == 0) return
        val lp = indicator.layoutParams
        if (lp.width != tab.width) {
            lp.width = tab.width
            indicator.layoutParams = lp
        }
        val x = tab.left.toFloat()
        if (animate) Motion.spring(indicator, DynamicAnimation.TRANSLATION_X, x, 600f, 0.62f)
        else indicator.translationX = x
    }

    private fun switchTo(agent: Agent) {
        if (store.mode == agent) return
        store.mode = agent
        placeIndicator(animate = true)
        ChatWidgetProvider.refreshAll(this)
        ChatWorker.refresh(this, agent)
        render()
    }

    // ---------- 첨부 ----------

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        @Suppress("DEPRECATION")
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != PICK || resultCode != RESULT_OK || data == null) return
        val uris = buildList {
            data.clipData?.let { c -> for (i in 0 until c.itemCount) add(c.getItemAt(i).uri) }
            data.data?.let { if (isEmpty()) add(it) }
        }
        uris.forEach { uri ->
            runCatching { contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }
            var name = "file"
            contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                if (c.moveToFirst()) c.getString(0)?.let { name = it }
            }
            pending += name to uri
        }
        renderPending(animateLast = true)
    }

    private fun pickFile() {
        if (store.mode == Agent.DUET) {
            Toast.makeText(this, "Duet에는 아직 위젯에서 파일을 보낼 수 없어요. 오른쪽 위 버튼으로 앱을 열어 보내 주세요.", Toast.LENGTH_LONG).show()
            return
        }
        val i = Intent(Intent.ACTION_OPEN_DOCUMENT)
            .addCategory(Intent.CATEGORY_OPENABLE)
            .setType("*/*")
            .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
        @Suppress("DEPRECATION")
        startActivityForResult(i, PICK)
    }

    private fun renderPending(animateLast: Boolean = false) {
        pendingBox.removeAllViews()
        pendingBox.visibility = if (pending.isEmpty()) View.GONE else View.VISIBLE
        pending.forEachIndexed { index, (name, _) ->
            val chip = TextView(this)
            val d = resources.displayMetrics.density
            chip.text = name
            chip.isSingleLine = true
            chip.ellipsize = android.text.TextUtils.TruncateAt.MIDDLE
            chip.textSize = 14f
            chip.setTextColor(themeColor(R.attr.hText))
            chip.minHeight = (40 * d).toInt()
            chip.gravity = android.view.Gravity.CENTER_VERTICAL
            chip.setPadding((14 * d).toInt(), 0, (12 * d).toInt(), 0)
            chip.setBackgroundResource(R.drawable.btn_secondary)
            val close = getDrawable(R.drawable.ic_close)!!.mutate()
            close.setTint(themeColor(R.attr.hMuted))
            chip.setCompoundDrawablesRelativeWithIntrinsicBounds(null, null, close, null)
            chip.compoundDrawablePadding = (10 * d).toInt()
            chip.contentDescription = "$name 첨부 취소"
            chip.isFocusable = true
            chip.setOnClickListener {
                pending.removeAt(index)
                renderPending()
            }
            chip.layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT)
                .apply { topMargin = (4 * d).toInt() }
            pendingBox.addView(chip)
            Motion.pressable(chip, depth = 0.95f)
            if (animateLast && index == pending.lastIndex) Motion.popIn(chip, 20 * d)
        }
    }

    // ---------- 보내기 ----------

    private fun send() {
        val text = input.text.toString().trim()
        if (text.isEmpty() && pending.isEmpty()) return
        val agent = store.mode
        if (!Http(this).hasCookie(agent.origin, agent.sessionCookie)) {
            startActivity(LoginActivity.intent(this, agent))
            return
        }
        Motion.kick(send)
        input.setText("")
        val files = pending.toList()
        pending.clear()
        renderPending()
        ChatWorker.send(this, agent, text, files)
    }

    // ---------- 그리기 ----------

    private fun render() {
        val mode = store.mode
        tabDuet.isSelected = mode == Agent.DUET
        tabDots.isSelected = mode == Agent.DOTS
        placeIndicator(animate = false)
        input.hint = "${mode.label}에게 메시지"

        val switched = shownMode != mode
        if (switched) shownIds.clear()
        list.removeAllViews()
        val msgs = store.messages(mode)
        if (msgs.isEmpty()) {
            list.addView(ChatBubbles.create(this, ChatMessage("empty", false, "${mode.label}와의 대화가 여기에 보여요.", ""), muted = true))
        }
        val d = resources.displayMetrics.density
        var delay = 0L
        msgs.forEach { m ->
            val v = ChatBubbles.create(this, m) { a -> Downloads.start(this, mode, a) }
            list.addView(v)
            // 처음 그릴 때가 아니라, 새로 도착한 메시지만 통통 튀게
            if (!switched && shownMode != null && m.id !in shownIds) {
                Motion.popIn(v, 28 * d, delay)
                delay += 70
            }
        }
        shownIds.clear()
        msgs.forEach { shownIds += it.id }
        shownMode = mode

        val s = store.status(mode)
        status.text = if (s.contains("로그인")) "$s 눌러서 로그인하세요." else s
        status.visibility = if (s.isEmpty()) View.GONE else View.VISIBLE
        breathe(s.endsWith("…"))
        scroll.post { scroll.smoothScrollTo(0, list.height) }
    }

    /** 작업 중일 때 상태 문구가 천천히 숨 쉰다(투명도만). */
    private fun breathe(on: Boolean) {
        if (on && Motion.enabled()) {
            if (pulse == null) {
                pulse = ObjectAnimator.ofFloat(status, View.ALPHA, 1f, 0.45f).apply {
                    duration = 900
                    repeatMode = ValueAnimator.REVERSE
                    repeatCount = ValueAnimator.INFINITE
                    start()
                }
            }
        } else {
            pulse?.cancel()
            pulse = null
            status.alpha = 1f
        }
    }

    companion object {
        private const val PICK = 41
    }
}
