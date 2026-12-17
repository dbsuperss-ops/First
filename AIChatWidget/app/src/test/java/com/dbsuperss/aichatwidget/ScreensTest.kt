package com.dbsuperss.aichatwidget

import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ListView
import app.cash.paparazzi.DeviceConfig
import app.cash.paparazzi.Paparazzi
import org.junit.Rule
import org.junit.Test

/** 기기 없이 화면을 이미지로 그려 디자인을 확인하는 렌더링 테스트(두 테마). */
class ScreensTest {
    @get:Rule
    val paparazzi = Paparazzi(deviceConfig = DeviceConfig.PIXEL_6, theme = "Theme.Hall.Refract")

    private val sample = listOf(
        ChatMessage("1", true, "오늘 오후 일정 정리해줘", ""),
        ChatMessage("2", false, "오후에는 3시에 디자인 리뷰, 5시에 주간 회의가 있어요. 회의 자료는 드라이브의 ‘주간 보고’ 폴더에 있습니다.", ""),
        ChatMessage("3", true, "이 시안도 같이 봐줘", "", listOf(Attachment("홈화면_시안_v3.png", "local"))),
        ChatMessage("4", false, "3시 30분으로 옮기면 참석자 두 명이 겹쳐요. 정리한 표를 붙였어요.", "", listOf(Attachment("오후_일정표.xlsx", "f1"))),
    )

    private fun themes() = listOf(
        UiTheme.REFRACT to "Theme.Hall.Refract",
        UiTheme.MIDNIGHT to "Theme.Hall.Midnight",
        UiTheme.GLASS to "Theme.Hall.Glass",
        UiTheme.AUTO to "Theme.Hall.Auto",
    )

    /** 배경화면 대신: 밝은 곳과 어두운 곳이 섞인 그라데이션(유리 대비 확인용, 흐림은 기기에서만). */
    private fun wallpaper(theme: UiTheme, content: View): View {
        if (theme != UiTheme.GLASS) return content
        val wall = FrameLayout(paparazzi.context)
        wall.background = android.graphics.drawable.GradientDrawable(
            android.graphics.drawable.GradientDrawable.Orientation.TL_BR,
            intArrayOf(0xFF2E5E73.toInt(), 0xFFE9DCCB.toInt(), 0xFFD39C7A.toInt()),
        )
        wall.addView(content)
        return wall
    }

    /** 렌더링 환경에는 Claude·ChatGPT 앱이 없으므로 로고 자리에 쓸 임시 아이콘 */
    private fun fakeLogos(size: Int): Map<Agent, android.graphics.Bitmap> {
        fun logo(color: Int) = android.graphics.Bitmap.createBitmap(size, size, android.graphics.Bitmap.Config.ARGB_8888).also {
            val p = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply { this.color = color }
            android.graphics.Canvas(it).drawRoundRect(0f, 0f, size.toFloat(), size.toFloat(), size * 0.28f, size * 0.28f, p)
        }
        val dots = AppIcons.drawable(paparazzi.context, Agent.DOTS)!!
        val dotsBitmap = android.graphics.Bitmap.createBitmap(size, size, android.graphics.Bitmap.Config.ARGB_8888)
            .also { dots.setBounds(0, 0, size, size); dots.draw(android.graphics.Canvas(it)) }
        return mapOf(Agent.DUET to logo(0xFFD97757.toInt()), Agent.DOTS to dotsBitmap)
    }

    @Test
    fun widget() {
        AppIcons.override = fakeLogos((30 * paparazzi.context.resources.displayMetrics.density).toInt())
        for ((theme, style) in themes()) {
            paparazzi.unsafeUpdateConfig(theme = style)
            val ctx = paparazzi.context
            val d = ctx.resources.displayMetrics.density
            val root = ChatWidgetProvider.paint(ctx, theme, Agent.DUET, false, "").apply(ctx, FrameLayout(ctx))
            // 위젯 목록은 원격 어댑터 대신 같은 항목 RemoteViews로 채워 그린다
            val listView = root.findViewById<ListView>(R.id.conversation_list)
            val parent = listView.parent as FrameLayout
            parent.removeAllViews()
            val column = LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL }
            sample.forEach { m -> column.addView(ChatWidgetProvider.item(ctx, theme, m).apply(ctx, column)) }
            parent.addView(column, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, android.view.Gravity.BOTTOM))
            val wall = FrameLayout(ctx)
            if (theme == UiTheme.GLASS) wall.background = android.graphics.drawable.GradientDrawable(
                android.graphics.drawable.GradientDrawable.Orientation.TL_BR,
                intArrayOf(0xFF2E5E73.toInt(), 0xFFE9DCCB.toInt(), 0xFFD39C7A.toInt()),
            ) else wall.setBackgroundColor(0xFF8A9BA8.toInt())
            wall.setPadding((16 * d).toInt(), (40 * d).toInt(), (16 * d).toInt(), (40 * d).toInt())
            wall.addView(root, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, (360 * d).toInt()))
            paparazzi.snapshot(wall, "widget-${theme.name.lowercase()}")
        }
    }

    @Test
    fun chatPopup() {
        for ((theme, style) in themes()) {
            paparazzi.unsafeUpdateConfig(theme = style)
            val root = paparazzi.inflate<View>(R.layout.activity_chat)
            root.findViewById<View>(R.id.tab_duet).isSelected = true
            val ind = root.findViewById<View>(R.id.seg_indicator)
            ind.layoutParams = ind.layoutParams.apply { width = (100 * paparazzi.context.resources.displayMetrics.density).toInt() }
            val logos = fakeLogos((30 * paparazzi.context.resources.displayMetrics.density).toInt())
            for ((agent, icon, label) in listOf(Triple(Agent.DUET, R.id.icon_duet, R.id.label_duet), Triple(Agent.DOTS, R.id.icon_dots, R.id.label_dots))) {
                root.findViewById<android.widget.ImageView>(icon).apply { setImageBitmap(logos[agent]); visibility = View.VISIBLE; alpha = if (agent == Agent.DUET) 1f else 0.5f }
                root.findViewById<View>(label).visibility = View.GONE
            }
            AppIcons.override = logos
            root.findViewById<android.widget.ImageView>(R.id.icon_debate).apply {
                setImageBitmap(AppIcons.debateBitmap(paparazzi.context, logos.getValue(Agent.DUET).width)); visibility = View.VISIBLE; alpha = 0.5f
            }
            root.findViewById<View>(R.id.label_debate).visibility = View.GONE
            val list = root.findViewById<LinearLayout>(R.id.messages)
            sample.forEach { m -> list.addView(ChatBubbles.create(paparazzi.context, m) {}) }
            paparazzi.snapshot(wallpaper(theme, root), "popup-${theme.name.lowercase()}")
        }
    }

    private val debateSample = listOf(
        ChatMessage("debate-topic-1", true, "주제: 재택근무가 사무실 근무보다 나은가", ""),
        ChatMessage("d0", false, "재택은 출퇴근 시간을 없애 집중할 시간을 돌려줍니다. 성과로 평가하는 팀이라면 생산성도 떨어지지 않아요.", "", speaker = Speaker.CLAUDE),
        ChatMessage("d1", false, "집중 시간은 늘지만, 새로 들어온 사람이 옆에서 배우는 기회는 줄어요. 신입에게는 사무실이 더 낫습니다.", "", speaker = Speaker.GPT),
        ChatMessage("d2", false, "쟁점은 개인의 집중과 팀의 배움 사이의 균형입니다.\n질문: 신입이 재택으로도 잘 배우려면 무엇이 필요할까요?", "", speaker = Speaker.HOST),
    )

    /** 토론 화면: 합친 아이콘 탭, 말한 사람 표시, 횟수 고르기 */
    @Test
    fun debate() {
        for ((theme, style) in themes().take(2)) {
            paparazzi.unsafeUpdateConfig(theme = style)
            val ctx = paparazzi.context
            val d = ctx.resources.displayMetrics.density
            val logos = fakeLogos((30 * d).toInt())
            AppIcons.override = logos
            val root = paparazzi.inflate<View>(R.layout.activity_chat)
            root.findViewById<View>(R.id.tab_debate).isSelected = true
            for ((agent, icon, label) in listOf(Triple(Agent.DUET, R.id.icon_duet, R.id.label_duet), Triple(Agent.DOTS, R.id.icon_dots, R.id.label_dots))) {
                root.findViewById<android.widget.ImageView>(icon).apply { setImageBitmap(logos[agent]); visibility = View.VISIBLE; alpha = 0.5f }
                root.findViewById<View>(label).visibility = View.GONE
            }
            root.findViewById<android.widget.ImageView>(R.id.icon_debate).apply { setImageBitmap(AppIcons.debateBitmap(ctx, (30 * d).toInt())); visibility = View.VISIBLE }
            root.findViewById<View>(R.id.label_debate).visibility = View.GONE
            // 표시 막대를 세 번째 칸으로(실기기에서는 placeIndicator가 한다)
            val ind = root.findViewById<View>(R.id.seg_indicator)
            ind.layoutParams = ind.layoutParams.apply { width = (100 * d).toInt() }
            ind.translationX = 200 * d
            root.findViewById<View>(R.id.debate_actions).visibility = View.VISIBLE
            root.findViewById<View>(R.id.btn_open).visibility = View.GONE
            root.findViewById<View>(R.id.btn_attach).visibility = View.GONE
            root.findViewById<android.widget.EditText>(R.id.input).hint = "다음 라운드에 덧붙일 말 (선택)"
            root.findViewById<android.widget.TextView>(R.id.status).apply { text = "1라운드가 끝났어요."; visibility = View.VISIBLE }
            val list = root.findViewById<LinearLayout>(R.id.messages)
            debateSample.forEach { m -> list.addView(ChatBubbles.create(ctx, m)) }
            paparazzi.snapshot(root, "debate-popup-${theme.name.lowercase()}")

            val w = ChatWidgetProvider.paint(ctx, theme, Agent.DUET, true, "1라운드: ChatGPT 차례…").apply(ctx, FrameLayout(ctx))
            val listView = w.findViewById<ListView>(R.id.conversation_list)
            val parent = listView.parent as FrameLayout
            parent.removeAllViews()
            val column = LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL }
            debateSample.forEach { m -> column.addView(ChatWidgetProvider.item(ctx, theme, m).apply(ctx, column)) }
            parent.addView(column, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, android.view.Gravity.BOTTOM))
            val wall = FrameLayout(ctx)
            wall.setBackgroundColor(0xFF8A9BA8.toInt())
            wall.setPadding((16 * d).toInt(), (40 * d).toInt(), (16 * d).toInt(), (40 * d).toInt())
            wall.addView(w, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, (360 * d).toInt()))
            paparazzi.snapshot(wall, "debate-widget-${theme.name.lowercase()}")
        }
    }

    /** 키보드가 올라와 자리가 좁을 때: 대화 목록이 줄고 입력창은 제 크기 그대로여야 한다 */
    @Test
    fun popupSqueezed() {
        paparazzi.unsafeUpdateConfig(theme = "Theme.Hall.Midnight")
        val ctx = paparazzi.context
        val d = ctx.resources.displayMetrics.density
        val root = paparazzi.inflate<View>(R.layout.activity_chat) as FrameLayout
        val list = root.findViewById<LinearLayout>(R.id.messages)
        sample.forEach { m -> list.addView(ChatBubbles.create(ctx, m) {}) }
        val scroll = root.findViewById<View>(R.id.scroll)
        scroll.layoutParams = scroll.layoutParams.apply { height = (500 * d).toInt() } // 일부러 너무 크게
        root.setPadding(0, 0, 0, (560 * d).toInt()) // 키보드 자리
        root.measure(
            View.MeasureSpec.makeMeasureSpec((412 * d).toInt(), View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec((915 * d).toInt(), View.MeasureSpec.EXACTLY),
        )
        val input = root.findViewById<View>(R.id.input).parent as View
        org.junit.Assert.assertTrue("입력창 높이 ${input.measuredHeight / d}dp", input.measuredHeight >= (52 * d).toInt())
        paparazzi.snapshot(root, "popup-squeezed")
    }

    /** 위젯 고르는 화면의 미리보기 레이아웃 */
    @Test
    fun preview() {
        val ctx = paparazzi.context
        val d = ctx.resources.displayMetrics.density
        val root = android.widget.RemoteViews(ctx.packageName, R.layout.widget_preview).apply(ctx, FrameLayout(ctx))
        val wall = FrameLayout(ctx)
        wall.addView(root, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, (300 * d).toInt()))
        paparazzi.snapshot(wall, "widget-preview")
    }

    @Test
    fun settings() {
        for ((theme, style) in themes()) {
            paparazzi.unsafeUpdateConfig(theme = style)
            val root = paparazzi.inflate<View>(R.layout.activity_main)
            val tiles = mapOf(
                UiTheme.REFRACT to (R.id.theme_refract to R.id.check_refract),
                UiTheme.MIDNIGHT to (R.id.theme_midnight to R.id.check_midnight),
                UiTheme.GLASS to (R.id.theme_glass to R.id.check_glass),
                UiTheme.AUTO to (R.id.theme_auto to R.id.check_auto),
            )
            tiles.forEach { (t, ids) ->
                root.findViewById<View>(ids.first).isSelected = t == theme
                root.findViewById<View>(ids.second).visibility = if (t == theme) View.VISIBLE else View.INVISIBLE
            }
            root.findViewById<View>(R.id.logout_duet).visibility = View.GONE
            root.findViewById<View>(R.id.login_dots).visibility = View.GONE
            root.findViewById<android.widget.TextView>(R.id.state_duet).text = "로그인이 필요해요"
            root.findViewById<android.widget.TextView>(R.id.state_dots).text = "로그인됨"
            paparazzi.snapshot(wallpaper(theme, root), "settings-${theme.name.lowercase()}")
        }
    }
}
