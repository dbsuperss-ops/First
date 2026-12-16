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

    private fun themes() = listOf(UiTheme.REFRACT to "Theme.Hall.Refract", UiTheme.MIDNIGHT to "Theme.Hall.Midnight")

    @Test
    fun widget() {
        for ((theme, style) in themes()) {
            paparazzi.unsafeUpdateConfig(theme = style)
            val ctx = paparazzi.context
            val d = ctx.resources.displayMetrics.density
            val root = ChatWidgetProvider.paint(ctx, theme, Agent.DUET, "").apply(ctx, FrameLayout(ctx))
            // 위젯 목록은 원격 어댑터 대신 같은 항목 RemoteViews로 채워 그린다
            val listView = root.findViewById<ListView>(R.id.conversation_list)
            val parent = listView.parent as FrameLayout
            parent.removeAllViews()
            val column = LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL }
            sample.forEach { m -> column.addView(ChatWidgetProvider.item(ctx, theme, m).apply(ctx, column)) }
            parent.addView(column, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, android.view.Gravity.BOTTOM))
            val wall = FrameLayout(ctx)
            wall.setBackgroundColor(0xFF8A9BA8.toInt())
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
            ind.layoutParams = ind.layoutParams.apply { width = (150 * paparazzi.context.resources.displayMetrics.density).toInt() }
            val list = root.findViewById<LinearLayout>(R.id.messages)
            sample.forEach { m -> list.addView(ChatBubbles.create(paparazzi.context, m) {}) }
            paparazzi.snapshot(root, "popup-${theme.name.lowercase()}")
        }
    }

    @Test
    fun settings() {
        for ((theme, style) in themes()) {
            paparazzi.unsafeUpdateConfig(theme = style)
            val root = paparazzi.inflate<View>(R.layout.activity_main)
            root.findViewById<View>(if (theme == UiTheme.REFRACT) R.id.theme_refract else R.id.theme_midnight).isSelected = true
            root.findViewById<View>(if (theme == UiTheme.REFRACT) R.id.check_midnight else R.id.check_refract).visibility = View.INVISIBLE
            root.findViewById<View>(R.id.logout_duet).visibility = View.GONE
            root.findViewById<View>(R.id.login_dots).visibility = View.GONE
            root.findViewById<android.widget.TextView>(R.id.state_duet).text = "로그인이 필요해요"
            root.findViewById<android.widget.TextView>(R.id.state_dots).text = "로그인됨"
            paparazzi.snapshot(root, "settings-${theme.name.lowercase()}")
        }
    }
}
