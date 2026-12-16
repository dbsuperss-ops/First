package com.dbsuperss.aichatwidget

import android.content.Context
import android.view.Gravity
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.TextView

/** 대화 팝업의 말풍선. */
object ChatBubbles {
    fun create(context: Context, text: String, mine: Boolean, muted: Boolean): TextView {
        val tv = TextView(context)
        tv.text = text
        tv.setTextIsSelectable(true)
        tv.textSize = 15f
        val pad = (10 * context.resources.displayMetrics.density).toInt()
        tv.setPadding(pad + 2, pad, pad + 2, pad)
        tv.setBackgroundResource(if (mine) R.drawable.bubble_me else R.drawable.bubble_agent)
        tv.setTextColor(context.getColor(if (muted) R.color.text_muted else R.color.text_main))
        val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        lp.gravity = if (mine) Gravity.END else Gravity.START
        lp.topMargin = pad / 2
        lp.bottomMargin = pad / 2
        if (mine) lp.marginStart = pad * 4 else lp.marginEnd = pad * 4
        tv.layoutParams = lp
        return tv
    }
}
