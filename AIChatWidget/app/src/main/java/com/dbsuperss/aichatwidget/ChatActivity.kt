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
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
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
    private lateinit var tabDuet: View
    private lateinit var tabDots: View
    private lateinit var indicator: View
    private lateinit var pendingBox: LinearLayout
    private lateinit var send: ImageButton

    private val pending = ArrayList<Pair<String, Uri>>()
    private val shownIds = HashSet<String>()
    private var shownMode: Agent? = null
    private var pulse: ObjectAnimator? = null
    private var closing = false
    /** 위젯 자리(화면 좌표). 있으면 그 자리에서 펼치고, 없으면 아래에서 올라오는 시트. */
    private var anchor: android.graphics.Rect? = null

    private var shownSig: String? = null

    /** 지금 보고 있는 에이전트의 대화·상태가 바뀔 때만 다시 그린다. */
    private val listener = SharedPreferences.OnSharedPreferenceChangeListener { _, key ->
        val mode = store.mode
        if (key == "mode" || key == "msgs_${mode.name}" || key == "status_${mode.name}") render()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        store = Store(this)
        setTheme(store.theme.popup)
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_chat)
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_VISIBLE or WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)

        root = findViewById(R.id.root)
        // 키보드 높이를 직접 받아 그만큼 비운다. 창 크기 조절(adjustResize)은 투명 팝업이나
        // 최신 안드로이드에서 기기마다 안 먹힐 수 있어 거기에 기대지 않는다.
        WindowCompat.setDecorFitsSystemWindows(window, false)
        ViewCompat.setOnApplyWindowInsetsListener(root) { v, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
            val ime = insets.getInsets(WindowInsetsCompat.Type.ime())
            v.setPadding(bars.left, bars.top, bars.right, maxOf(bars.bottom, ime.bottom))
            WindowInsetsCompat.CONSUMED
        }
        card = findViewById(R.id.card)
        list = findViewById(R.id.messages)
        scroll = findViewById(R.id.scroll)
        status = findViewById(R.id.status)
        input = findViewById(R.id.input)
        tabDuet = findViewById(R.id.tab_duet)
        tabDots = findViewById(R.id.tab_dots)
        showLogos()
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

        anchor = resolveAnchor()
        if (anchor != null) {
            val lp = card.layoutParams as android.widget.FrameLayout.LayoutParams
            lp.gravity = android.view.Gravity.TOP or android.view.Gravity.START
            lp.setMargins(0, 0, 0, 0)
            card.layoutParams = lp
            // 위젯과 같은 모습으로: 손잡이 없이 위젯과 같은 안쪽 여백
            findViewById<View>(R.id.handle).visibility = View.GONE
            card.setPadding(card.paddingLeft, (14 * resources.displayMetrics.density).toInt(), card.paddingRight, card.paddingBottom)
            card.visibility = View.INVISIBLE // 자리를 잡은 뒤 보인다
        }

        root.setOnClickListener { dismiss() }
        root.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> fitCard() }
        setupDrag(findViewById(R.id.handle))

        // 세그먼트 크기가 정해지면 선택 표시를 제자리에
        findViewById<View>(R.id.segment).addOnLayoutChangeListener { _, l, _, r, _, ol, _, or, _ ->
            if (r - l != or - ol) placeIndicator(animate = false)
        }

        // 위젯 자리에서 펼쳐지거나, 아래에서 통통 튀어 오르며 등장
        if (anchor != null) {
            card.post { fitCard(); card.post { expandFromWidget(savedInstanceState == null) } }
        } else if (savedInstanceState == null && Motion.enabled()) {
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
                    else Motion.spring(card, DynamicAnimation.TRANSLATION_Y, 0f, SpringForce.STIFFNESS_MEDIUM, 0.7f, vy)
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
        val done = {
            finish()
            @Suppress("DEPRECATION")
            overridePendingTransition(0, 0)
        }
        if (anchor != null && velocity == 0f) {
            // 위젯 자리로 다시 접혀 들어간다
            card.pivotY = 0f
            Motion.spring(card, DynamicAnimation.SCALE_X, 0.96f, 900f, SpringForce.DAMPING_RATIO_NO_BOUNCY)
            Motion.spring(card, DynamicAnimation.SCALE_Y, 0.96f, 900f, SpringForce.DAMPING_RATIO_NO_BOUNCY)
            card.animate().alpha(0f).setDuration(140).withEndAction { done() }.start()
        } else {
            Motion.spring(card, DynamicAnimation.TRANSLATION_Y, card.height + 200f, 700f, SpringForce.DAMPING_RATIO_NO_BOUNCY, velocity) { done() }
        }
        root.animate().alpha(0f).setDuration(180).start()
    }

    /**
     * 카드 크기와 위치를 맞춘다.
     * 위젯 자리 모드: 위젯과 같은 위치·너비·높이에서 시작하고, 키보드가 올라와 자리가 모자라면 스프링으로 위로 비켜선다.
     * 시트 모드: 키보드가 올라와도 위쪽(전환 버튼)이 잘리지 않게 대화 목록 높이를 줄인다.
     */
    private fun fitCard() {
        val d = resources.displayMetrics.density
        val others = card.height - scroll.height
        if (others <= 0) return
        val contentH = root.height - root.paddingTop - root.paddingBottom
        val a = anchor
        if (a == null) {
            val available = contentH - (16 * d).toInt() - others
            // 공간이 좁으면 대화 목록을 줄여서라도 입력창은 늘 보이게
            setScrollHeight(available.coerceAtMost((380 * d).toInt()).coerceAtLeast(minOf((80 * d).toInt(), available.coerceAtLeast(0))))
            return
        }
        val loc = IntArray(2)
        root.getLocationOnScreen(loc)
        val margin = (8 * d).toInt()
        val lp = card.layoutParams as android.widget.FrameLayout.LayoutParams
        // 너비와 가로 위치는 위젯 그대로
        val left = (a.left - loc[0] - root.paddingLeft).coerceAtLeast(0)
        val width = a.width().coerceAtMost(root.width - root.paddingLeft - root.paddingRight)
        // 높이: 위젯 높이를 기본으로, 화면에 들어가는 만큼
        val wantScroll = (a.height() - others).coerceAtLeast((120 * d).toInt())
        val room = contentH - others - margin * 2
        val scrollH = wantScroll.coerceAtMost(room).coerceAtLeast(minOf((80 * d).toInt(), room.coerceAtLeast(0)))
        setScrollHeight(scrollH)
        val cardH = others + scrollH
        val desiredTop = a.top - loc[1] - root.paddingTop
        val top = desiredTop.coerceAtMost(contentH - cardH - margin).coerceAtLeast(margin)
        if (lp.leftMargin != left || lp.width != width || lp.topMargin != top) {
            val shift = (lp.topMargin - top).toFloat()
            val moving = card.visibility == View.VISIBLE && lp.topMargin != top
            lp.leftMargin = left
            lp.width = width
            lp.topMargin = top
            card.layoutParams = lp
            if (moving) {
                // 키보드에 밀려 올라갈 때 툭 튀지 않고 스프링으로 따라간다
                card.translationY += shift
                Motion.spring(card, DynamicAnimation.TRANSLATION_Y, 0f, 520f, 0.78f)
            }
        }
    }

    private fun setScrollHeight(h: Int) {
        val lp = scroll.layoutParams
        if (lp.height != h) {
            lp.height = h
            scroll.post { scroll.layoutParams = lp; scroll.fullScroll(ScrollView.FOCUS_DOWN) }
        }
    }

    /** 위젯을 누른 자리(sourceBounds)를 정한다. 목록 항목을 누르면 항목 자리만 오므로 저장해 둔 위젯 자리를 쓴다. */
    private fun resolveAnchor(): android.graphics.Rect? {
        if (!intent.getBooleanExtra(EXTRA_FROM_WIDGET, false)) return null
        val src = intent.sourceBounds
        return if (intent.getBooleanExtra(EXTRA_FROM_ITEM, false)) {
            // 저장된 위젯 자리가 없으면 말풍선 자리 대신 아래 시트로 연다
            store.widgetBounds
        } else {
            src?.also { store.widgetBounds = it }
        }
    }

    /** 위젯이 그 자리에서 살짝 부풀며 대화창으로 바뀐다. */
    private fun expandFromWidget(animate: Boolean) {
        card.visibility = View.VISIBLE
        if (!animate || !Motion.enabled()) return
        card.pivotX = card.width / 2f
        card.pivotY = 0f
        card.alpha = 0.6f
        card.scaleX = 0.97f
        card.scaleY = 0.97f
        card.animate().alpha(1f).setDuration(120).start()
        Motion.scale(card, 1f, 700f, 0.6f)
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
        if (animate) Motion.spring(indicator, DynamicAnimation.TRANSLATION_X, x, 600f, 0.75f)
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

    /** 설치된 앱의 아이콘을 탭 로고로. 없으면 글자 이름을 그대로 둔다. */
    private fun showLogos() {
        val size = (30 * resources.displayMetrics.density).toInt()
        for ((agent, icon, label) in listOf(
            Triple(Agent.DUET, R.id.icon_duet, R.id.label_duet),
            Triple(Agent.DOTS, R.id.icon_dots, R.id.label_dots),
        )) {
            val b = AppIcons.bitmap(this, agent, size) ?: continue
            findViewById<android.widget.ImageView>(icon).apply { setImageBitmap(b); visibility = View.VISIBLE }
            findViewById<View>(label).visibility = View.GONE
        }
    }

    private fun render() {
        val mode = store.mode
        tabDuet.isSelected = mode == Agent.DUET
        tabDots.isSelected = mode == Agent.DOTS
        // 고르지 않은 쪽 로고는 흐리게
        findViewById<View>(R.id.icon_duet).alpha = if (mode == Agent.DUET) 1f else 0.5f
        findViewById<View>(R.id.icon_dots).alpha = if (mode == Agent.DOTS) 1f else 0.5f
        placeIndicator(animate = false)
        input.hint = "${mode.label}에게 메시지"

        val switched = shownMode != mode
        if (switched) shownIds.clear()
        val msgs = store.messages(mode)
        val sig = msgs.joinToString("\u0000") { it.id + "\u0001" + it.text + "\u0001" + it.attachments.size }
        val s = store.status(mode)
        status.text = if (s.contains("로그인")) "$s 눌러서 로그인하세요." else s
        status.visibility = if (s.isEmpty()) View.GONE else View.VISIBLE
        breathe(s.endsWith("…"))
        // 대화가 그대로면 목록을 다시 만들지 않는다(스크롤 위치·선택 유지)
        if (!switched && sig == shownSig) return
        shownSig = sig
        val atBottom = scroll.getChildAt(0)?.let { it.bottom - (scroll.height + scroll.scrollY) <= 48 * resources.displayMetrics.density } ?: true
        val arrived = msgs.any { it.id !in shownIds }
        list.removeAllViews()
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

        if (switched || atBottom || arrived) scroll.post { scroll.smoothScrollTo(0, list.height) }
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
        const val EXTRA_FROM_WIDGET = "from_widget"
        const val EXTRA_FROM_ITEM = "from_item"
        private const val PICK = 41
    }
}
