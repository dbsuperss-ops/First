package com.dbsuperss.aichatwidget

import android.content.Context
import android.util.TypedValue
import androidx.annotation.AttrRes

/** 설정에서 고르는 화면 테마. 위젯은 테마 속성을 못 읽어서 테마별 고정 리소스를 쓴다. */
enum class UiTheme(
    val label: String,
    val screen: Int,
    val popup: Int,
    val widget: WidgetSkin,
) {
    REFRACT(
        "Refract", R.style.Theme_Hall_Refract, R.style.Theme_Hall_Popup_Refract,
        WidgetSkin(
            bg = R.drawable.w_bg_r, track = R.drawable.w_track_r, selected = R.drawable.w_sel_r, idle = R.drawable.w_idle_r,
            input = R.drawable.w_input_r, send = R.drawable.w_send_r, icon = R.drawable.w_icon_r,
            bubbleMe = R.drawable.w_bubble_me_r, bubbleAgent = R.drawable.w_bubble_agent_r,
            text = R.color.refract_text, muted = R.color.refract_muted, accent = R.color.refract_accent, onAccent = R.color.refract_on_accent,
        ),
    ),
    MIDNIGHT(
        "Midnight", R.style.Theme_Hall_Midnight, R.style.Theme_Hall_Popup_Midnight,
        WidgetSkin(
            bg = R.drawable.w_bg_m, track = R.drawable.w_track_m, selected = R.drawable.w_sel_m, idle = R.drawable.w_idle_m,
            input = R.drawable.w_input_m, send = R.drawable.w_send_m, icon = R.drawable.w_icon_m,
            bubbleMe = R.drawable.w_bubble_me_m, bubbleAgent = R.drawable.w_bubble_agent_m,
            text = R.color.midnight_text, muted = R.color.midnight_muted, accent = R.color.midnight_accent, onAccent = R.color.midnight_on_accent,
        ),
    ),
    GLASS(
        "Glass", R.style.Theme_Hall_Glass, R.style.Theme_Hall_Popup_Glass,
        WidgetSkin(
            bg = R.drawable.w_bg_g, track = R.drawable.w_track_g, selected = R.drawable.w_sel_g, idle = R.drawable.w_idle_g,
            input = R.drawable.w_input_g, send = R.drawable.w_send_g, icon = R.drawable.w_icon_g,
            bubbleMe = R.drawable.w_bubble_me_g, bubbleAgent = R.drawable.w_bubble_agent_g,
            text = R.color.glass_text, muted = R.color.glass_muted, accent = R.color.glass_accent, onAccent = R.color.glass_on_accent,
        ),
    ),
    /** 배경화면 색을 따른다(Android 12+). 그 아래에서는 밝은 모드 Refract, 어두운 모드 Midnight 색. */
    AUTO(
        "Auto", R.style.Theme_Hall_Auto, R.style.Theme_Hall_Popup_Auto,
        WidgetSkin(
            bg = R.drawable.w_bg_a, track = R.drawable.w_track_a, selected = R.drawable.w_sel_a, idle = R.drawable.w_idle_a,
            input = R.drawable.w_input_a, send = R.drawable.w_send_a, icon = R.drawable.w_icon_a,
            bubbleMe = R.drawable.w_bubble_me_a, bubbleAgent = R.drawable.w_bubble_agent_a,
            text = R.color.auto_text, muted = R.color.auto_muted, accent = R.color.auto_accent, onAccent = R.color.auto_on_accent,
        ),
    );
}

data class WidgetSkin(
    val bg: Int, val track: Int, val selected: Int, val idle: Int, val input: Int, val send: Int, val icon: Int,
    val bubbleMe: Int, val bubbleAgent: Int,
    val text: Int, val muted: Int, val accent: Int, val onAccent: Int,
)

/** 현재 테마의 색 토큰(?attr/h…)을 읽는다. */
fun Context.themeColor(@AttrRes attr: Int): Int {
    val tv = TypedValue()
    theme.resolveAttribute(attr, tv, true)
    return if (tv.resourceId != 0) getColor(tv.resourceId) else tv.data
}
