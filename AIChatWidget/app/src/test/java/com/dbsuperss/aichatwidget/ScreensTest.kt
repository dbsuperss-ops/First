package com.dbsuperss.aichatwidget

import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import app.cash.paparazzi.DeviceConfig
import app.cash.paparazzi.Paparazzi
import org.junit.Rule
import org.junit.Test

/** 기기 없이 화면을 이미지로 그려 디자인을 확인하는 렌더링 테스트. */
class ScreensTest {
    @get:Rule
    val paparazzi = Paparazzi(deviceConfig = DeviceConfig.PIXEL_6, theme = "AppTheme")

    private val sample = listOf(
        true to "오늘 오후 일정 정리해줘",
        false to "오후에는 3시에 디자인 리뷰, 5시에 주간 회의가 있어요. 회의 자료는 드라이브의 ‘주간 보고’ 폴더에 있습니다.",
        true to "디자인 리뷰 30분 미뤄줄 수 있어?",
        false to "3시 30분으로 옮기면 참석자 두 명이 겹쳐요. 그래도 옮길까요?",
    )

    @Test
    fun widget() {
        val root = paparazzi.inflate<View>(R.layout.widget_chat)
        root.findViewById<TextView>(R.id.conversation).text =
            sample.joinToString("\n\n") { (me, t) -> (if (me) "나  " else "Duet  ") + t }
        root.findViewById<TextView>(R.id.input_hint).text = "Claude Duet에게 메시지…"
        val frame = FrameLayout(paparazzi.context)
        val d = paparazzi.context.resources.displayMetrics.density
        frame.setPadding((16 * d).toInt(), (40 * d).toInt(), (16 * d).toInt(), 0)
        frame.addView(root, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, (300 * d).toInt()))
        paparazzi.snapshot(frame)
    }

    @Test
    fun chatPopup() {
        val root = paparazzi.inflate<View>(R.layout.activity_chat)
        root.findViewById<View>(R.id.tab_duet).isSelected = true
        val list = root.findViewById<LinearLayout>(R.id.messages)
        sample.forEach { (me, t) -> list.addView(ChatBubbles.create(paparazzi.context, t, me, muted = false)) }
        paparazzi.snapshot(root)
    }

    @Test
    fun settings() {
        paparazzi.snapshot(paparazzi.inflate<View>(R.layout.activity_main))
    }
}
