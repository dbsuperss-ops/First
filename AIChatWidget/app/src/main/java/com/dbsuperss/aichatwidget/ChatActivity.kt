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
    private lateinit var tabDebate: View
    private lateinit var debateActions: View
    private lateinit var openBtn: View
    private lateinit var attachBtn: View
    private lateinit var indicator: View
    private lateinit var pendingBox: LinearLayout
    private lateinit var send: ImageButton

    private val pending = ArrayList<Pair<String, Uri>>()
    private val shownIds = HashSet<String>()
    /** 마지막으로 그린 화면: 에이전트 이름 또는 "DEBATE" */
    private var shownMode: String? = null
    private var pulse: ObjectAnimator? = null
    private var closing = false
    /** 위젯 자리(화면 좌표). 있으면 그 자리에서 펼치고, 없으면 아래에서 올라오는 시트. */
    private var anchor: android.graphics.Rect? = null

    private var shownSig: String? = null

    /** 지금 보고 있는 에이전트의 대화·상태가 바뀔 때만 다시 그린다. */
    private val listener = SharedPreferences.OnSharedPreferenceChangeListener { _, key ->
        val view = viewKey()
        if (key == "mode" || key == "debate" || key == "debate_running" || key == "debate_open" ||
            key == "msgs_$view" || key == "status_$view"
        ) render()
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
            val bottom = maxOf(bars.bottom, ime.bottom)
            val changed = v.paddingBottom != bottom || v.paddingTop != bars.top
            v.setPadding(bars.left, bars.top, bars.right, bottom)
            // 키보드가 올라와도 창 크기는 그대로라 레이아웃 변경 알림이 안 올 수 있다: 직접 다시 맞춘다
            if (changed) v.post { fitCard() }
            WindowInsetsCompat.CONSUMED
        }
        card = findViewById(R.id.card)
        list = findViewById(R.id.messages)
        scroll = findViewById(R.id.scroll)
        status = findViewById(R.id.status)
        input = findViewById(R.id.input)
        tabDuet = findViewById(R.id.tab_duet)
        tabDots = findViewById(R.id.tab_dots)
        tabDebate = findViewById(R.id.tab_debate)
        debateActions = findViewById(R.id.debate_actions)
        showLogos()
        indicator = findViewById(R.id.seg_indicator)
        pendingBox = findViewById(R.id.pending_files)
        send = findViewById(R.id.btn_send)
        // 대화 목록이 포커스를 가져가면 커서가 입력창에서 빠진다
        scroll.isFocusable = false
        list.isFocusable = false
        shownDraft = viewKey()
        input.setText(store.prefs.getString(draftKey(shownDraft!!), ""))
        input.setSelection(input.text.length)
        focusInput()

        tabDuet.setOnClickListener { switchTo(Agent.DUET) }
        tabDots.setOnClickListener { switchTo(Agent.DOTS) }
        tabDebate.setOnClickListener { switchToDebate() }
        val open = findViewById<ImageButton>(R.id.btn_open)
        openBtn = open
        open.setOnClickListener { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(store.openUrl(store.mode)))) }
        val settings = findViewById<ImageButton>(R.id.btn_settings)
        settings.setOnClickListener { startActivity(Intent(this, MainActivity::class.java)) }
        val attach = findViewById<ImageButton>(R.id.btn_attach)
        attachBtn = attach
        attach.setOnClickListener { pickFile() }
        val nextRound = findViewById<View>(R.id.btn_next_round)
        val finish = findViewById<View>(R.id.btn_finish)
        nextRound.setOnClickListener { nextRound(final = false) }
        finish.setOnClickListener { nextRound(final = true) }
        // 지금 토론을 닫고 새 주제로(한쪽이 계속 실패해 마무리가 안 될 때도)
        val newTopic = findViewById<View>(R.id.btn_new_topic)
        newTopic.setOnClickListener {
            DebateWorker.close(this)
            input.requestFocus()
        }
        Motion.pressable(nextRound, finish, newTopic, depth = 0.95f)
        send.setOnClickListener { send() }
        input.setOnEditorActionListener { _, id, _ -> if (id == EditorInfo.IME_ACTION_SEND) { send(); true } else false }
        status.setOnClickListener {
            if (status.text.contains("로그인")) {
                // 토론에서는 로그인 문제로 멈춘 쪽(기록이 없으면 쿠키가 없는 쪽)
                val who = if (store.debate) DebateWorker.loginNeeded(this) ?: Agent.values().firstOrNull { !loggedIn(it) } ?: store.mode
                else store.mode
                startActivity(LoginActivity.intent(this, who))
            }
        }
        Motion.pressable(tabDuet, tabDots, tabDebate, depth = 0.95f)
        Motion.pressable(open, settings, attach, send, depth = 0.86f)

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
        // 토론 버튼·첨부 칩·여러 줄 입력으로 카드 높이가 바뀌어도 입력창이 화면 안에 남게
        card.addOnLayoutChangeListener { _, _, t, _, b, _, ot, _, ob -> if (b - t != ob - ot) card.post { fitCard() } }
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
        if (!store.debate) ChatWorker.refresh(this, store.mode)
    }

    override fun onPause() {
        saveDraft()
        store.prefs.unregisterOnSharedPreferenceChangeListener(listener)
        // 창에서 본 최신 내용을 바탕화면 위젯에도 바로 그린다
        ChatWidgetProvider.refreshAll(this)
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
        val others = chromeHeight()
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

    /**
     * 대화 목록을 뺀 카드의 높이(손잡이·전환 버튼·상태·입력창·여백).
     * 카드가 키보드에 눌려 잘려 있으면 화면에 보이는 높이는 0이 되기도 하므로, 각 부분을 제 크기로 다시 잰다.
     */
    private fun chromeHeight(): Int {
        val inner = card.width - card.paddingLeft - card.paddingRight
        if (inner <= 0) return 0
        val group = card as android.view.ViewGroup
        var h = card.paddingTop + card.paddingBottom
        for (i in 0 until group.childCount) {
            val c = group.getChildAt(i)
            if (c.visibility == View.GONE) continue
            val lp = c.layoutParams as android.view.ViewGroup.MarginLayoutParams
            h += lp.topMargin + lp.bottomMargin
            if (c === scroll) continue
            c.measure(
                View.MeasureSpec.makeMeasureSpec(inner - lp.leftMargin - lp.rightMargin, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED),
            )
            h += c.measuredHeight
        }
        return h
    }

    private fun setScrollHeight(h: Int) {
        val lp = scroll.layoutParams
        if (lp.height != h) {
            lp.height = h
            // fullScroll은 포커스를 대화 목록으로 옮겨 입력 중인 커서를 빼앗으므로 위치만 옮긴다
            scroll.post { scroll.layoutParams = lp; scroll.scrollTo(0, list.height) }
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
        val tab = when {
            store.debate -> tabDebate
            store.mode == Agent.DUET -> tabDuet
            else -> tabDots
        }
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
        if (store.mode == agent && !store.debate) return
        saveDraft()
        store.debate = false
        store.mode = agent
        loadDraft()
        placeIndicator(animate = true)
        ChatWidgetProvider.refreshAll(this)
        ChatWorker.refresh(this, agent)
        render()
    }

    private fun switchToDebate() {
        if (store.debate) return
        saveDraft()
        store.debate = true
        loadDraft()
        placeIndicator(animate = true)
        ChatWidgetProvider.refreshAll(this)
        render()
    }

    // ---------- 쓰던 글 ----------

    /** 입력창에 마지막으로 불러온 글이 속한 화면(에이전트 이름 또는 "DEBATE") */
    private var shownDraft: String? = null

    private fun draftKey(view: String) = "draft_$view"

    /** 쓰던 글을 화면별로 남겨 둔다. 창을 닫았다 다시 열어도 이어 쓸 수 있다. */
    private fun saveDraft() {
        val view = shownDraft ?: return
        store.prefs.edit().putString(draftKey(view), input.text.toString()).apply()
    }

    private fun loadDraft() {
        val view = viewKey()
        shownDraft = view
        input.setText(store.prefs.getString(draftKey(view), ""))
        input.setSelection(input.text.length)
    }

    /** 커서를 입력창에 두고 키보드를 띄운다. */
    private fun focusInput() {
        if (!input.isEnabled) return
        input.requestFocus()
        input.post {
            val imm = getSystemService(INPUT_METHOD_SERVICE) as android.view.inputmethod.InputMethodManager
            imm.showSoftInput(input, android.view.inputmethod.InputMethodManager.SHOW_IMPLICIT)
        }
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        // 창이 뜬 직후에는 키보드 요청이 무시되기도 해서, 창이 포커스를 받으면 한 번 더 붙인다
        if (hasFocus && !input.hasFocus()) focusInput()
    }

    private fun viewKey() = if (store.debate) "DEBATE" else store.mode.name

    private fun loggedIn(agent: Agent) = Http(this).hasCookie(agent.origin, agent.sessionCookie)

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
        if (store.debate) return debate()
        val text = input.text.toString().trim()
        if (text.isEmpty() && pending.isEmpty()) return
        val agent = store.mode
        // Duet이 사회를 보는 동안 Duet 대화에 다른 말이 끼면 사회자의 답을 알아볼 수 없어서 잠시 막는다
        if (store.debateRunning && agent == Agent.DUET) {
            Toast.makeText(this, "Duet이 토론 사회를 보는 중이에요. 라운드가 끝난 뒤 보내 주세요.", Toast.LENGTH_SHORT).show()
            return
        }
        if (!loggedIn(agent)) {
            startActivity(LoginActivity.intent(this, agent))
            return
        }
        Motion.kick(send)
        input.setText("")
        input.requestFocus()
        val files = pending.toList()
        pending.clear()
        renderPending()
        ChatWorker.send(this, agent, text, files)
    }

    /**
     * 토론 화면의 보내기 버튼.
     * 라운드 진행 중이면 멈추고, 라운드 사이면 입력한 말을 덧붙여 다음 라운드, 토론이 없으면 입력한 주제로 시작.
     */
    private fun debate() {
        if (store.debateRunning) {
            Motion.kick(send)
            DebateWorker.stop(this)
            return
        }
        if (store.debateOpen) {
            if (input.text.isNotBlank()) nextRound(final = false)
            return
        }
        val topic = input.text.toString().trim()
        if (topic.isEmpty() || !bothLoggedIn()) return
        Motion.kick(send)
        input.setText("")
        DebateWorker.start(this, topic)
        input.requestFocus()
    }

    /** 다음 라운드 또는 마무리 라운드. 입력창에 쓴 말은 사회자의 한마디로 함께 보낸다. */
    private fun nextRound(final: Boolean) {
        if (store.debateRunning || !store.debateOpen || !bothLoggedIn()) return
        val note = input.text.toString().trim().takeIf { it.isNotEmpty() }
        input.setText("")
        DebateWorker.next(this, note, final)
        input.requestFocus()
    }

    /** 둘 다 로그인돼 있어야 토론할 수 있다 */
    private fun bothLoggedIn(): Boolean {
        val missing = Agent.values().firstOrNull { !loggedIn(it) } ?: return true
        Toast.makeText(this, "토론하려면 ${missing.label}에도 로그인해 주세요.", Toast.LENGTH_SHORT).show()
        startActivity(LoginActivity.intent(this, missing))
        return false
    }

    // ---------- 그리기 ----------

    /** 설치된 앱의 아이콘을 탭 로고로. 없으면 글자 이름을 그대로 둔다. */
    private fun showLogos() {
        val size = (30 * resources.displayMetrics.density).toInt()
        for ((agent, icon, label) in listOf(
            Triple(Agent.DUET, R.id.icon_duet, R.id.label_duet),
            Triple(Agent.DOTS, R.id.icon_dots, R.id.label_dots),
            Triple(null, R.id.icon_debate, R.id.label_debate),
        )) {
            val b = (if (agent == null) AppIcons.debateBitmap(this, size) else AppIcons.bitmap(this, agent, size)) ?: continue
            findViewById<android.widget.ImageView>(icon).apply { setImageBitmap(b); visibility = View.VISIBLE }
            findViewById<View>(label).visibility = View.GONE
        }
    }

    private fun render() {
        val mode = store.mode
        val debating = store.debate
        val running = debating && store.debateRunning
        val between = debating && !running && store.debateOpen
        tabDuet.isSelected = !debating && mode == Agent.DUET
        tabDots.isSelected = !debating && mode == Agent.DOTS
        tabDebate.isSelected = debating
        // 고르지 않은 쪽 로고는 흐리게
        findViewById<View>(R.id.icon_duet).alpha = if (tabDuet.isSelected) 1f else 0.5f
        findViewById<View>(R.id.icon_dots).alpha = if (tabDots.isSelected) 1f else 0.5f
        findViewById<View>(R.id.icon_debate).alpha = if (debating) 1f else 0.5f
        placeIndicator(animate = false)
        input.hint = when {
            running -> "라운드가 진행 중이에요"
            between -> "다음 라운드에 덧붙일 말 (선택)"
            debating -> "토론 주제를 입력하세요"
            else -> "${mode.label}에게 메시지"
        }
        val wasEnabled = input.isEnabled
        input.isEnabled = !running
        if (!wasEnabled && !running) focusInput()
        // 토론 화면: 첨부·앱 열기 대신 라운드 버튼, 진행 중엔 보내기가 멈추기로
        openBtn.visibility = if (debating) View.GONE else View.VISIBLE
        attachBtn.visibility = if (debating) View.GONE else View.VISIBLE
        val showActions = between && debateActions.visibility != View.VISIBLE
        debateActions.visibility = if (between) View.VISIBLE else View.GONE
        if (showActions) Motion.popIn(debateActions, 16 * resources.displayMetrics.density)
        send.setImageResource(if (running) R.drawable.ic_stop_bar else R.drawable.ic_send_bar)
        send.contentDescription = when {
            running -> "이번 라운드 멈추기"
            between -> "덧붙인 말과 함께 다음 라운드"
            debating -> "토론 시작"
            else -> "보내기"
        }
        // 첨부해 둔 파일은 버리지 않고, 토론 화면에서만 숨긴다
        pendingBox.visibility = if (debating || pending.isEmpty()) View.GONE else View.VISIBLE

        val view = viewKey()
        val switched = shownMode != view
        if (switched) shownIds.clear()
        val msgs = store.currentMessages()
        val sig = msgs.joinToString("\u0000") { it.id + "\u0001" + it.text + "\u0001" + it.attachments.size }
        val s = store.currentStatus()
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
            val hint = if (debating) "주제를 주면 Claude와 ChatGPT가 토론하고 Duet이 사회를 봐요. Claude와 ChatGPT 둘 다 로그인돼 있어야 해요."
            else "${mode.label}와의 대화가 여기에 보여요."
            list.addView(ChatBubbles.create(this, ChatMessage("empty", false, hint, ""), muted = true))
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
        shownMode = view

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
