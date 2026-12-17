package com.dbsuperss.aichatwidget

import android.content.Context
import android.content.res.ColorStateList
import android.graphics.text.LineBreakConfig
import android.os.Build
import android.util.TypedValue
import android.view.Gravity
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.TextView

/** 대화 팝업의 말풍선과 첨부 칩. */
object ChatBubbles {

    /** 위젯 목록처럼 글자만 쓰는 곳의 표시 문구. */
    fun label(m: ChatMessage): String {
        val files = m.attachments.joinToString("\n") { "첨부: ${it.name}" }
        val who = m.speaker?.let { "${it.label}: " }.orEmpty()
        return who + listOf(m.text, files).filter { it.isNotBlank() }.joinToString("\n")
    }

    fun create(
        context: Context,
        message: ChatMessage,
        muted: Boolean = false,
        onAttachment: ((Attachment) -> Unit)? = null,
    ): LinearLayout {
        val d = context.resources.displayMetrics.density
        val pad = (10 * d).toInt()
        // 토론: Claude는 왼쪽, ChatGPT는 오른쪽, 사회(Duet)와 내 주제·덧붙인 말은 가운데
        val topic = message.speaker == Speaker.HOST || (message.fromMe && message.id.startsWith("debate-"))
        val right = if (message.speaker != null) message.speaker == Speaker.GPT else message.fromMe && !topic
        val box = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            gravity = when {
                topic -> Gravity.CENTER_HORIZONTAL
                right -> Gravity.END
                else -> Gravity.START
            }
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                topMargin = pad / 2
                bottomMargin = pad / 2
            }
        }
        val side = { lp: LinearLayout.LayoutParams ->
            when {
                topic -> { lp.marginStart = pad * 2; lp.marginEnd = pad * 2 }
                right -> lp.marginStart = pad * 5
                else -> lp.marginEnd = pad * 5
            }
            lp
        }
        message.speaker?.let { who ->
            // 누가 말했는지: 작은 로고와 이름
            val name = TextView(context)
            name.text = who.label
            name.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
            name.setTextColor(context.themeColor(R.attr.hMuted))
            name.gravity = Gravity.CENTER_VERTICAL
            val icon = (18 * d).toInt()
            AppIcons.speaker(context, who, icon).let { b ->
                val dr = android.graphics.drawable.BitmapDrawable(context.resources, b)
                dr.setBounds(0, 0, icon, icon)
                name.setCompoundDrawablesRelative(dr, null, null, null)
                name.compoundDrawablePadding = (6 * d).toInt()
            }
            name.setPadding(4, 0, 4, (4 * d).toInt())
            box.addView(name)
        }
        if (message.text.isNotBlank()) {
            val tv = TextView(context)
            tv.text = message.text
            tv.setTextIsSelectable(true)
            tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15.5f)
            tv.setLineSpacing(0f, 1.25f)
            if (Build.VERSION.SDK_INT >= 33) tv.lineBreakWordStyle = LineBreakConfig.LINE_BREAK_WORD_STYLE_PHRASE
            tv.setPadding(pad + 4, pad, pad + 4, pad)
            tv.setBackgroundResource(if (message.fromMe) R.drawable.bubble_me else R.drawable.bubble_agent)
            if (topic && message.fromMe) tv.gravity = Gravity.CENTER
            tv.setTextColor(context.themeColor(if (muted) R.attr.hMuted else R.attr.hText))
            tv.layoutParams = side(LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT))
            box.addView(tv)
        }
        message.attachments.forEach { a ->
            val chip = TextView(context)
            chip.text = a.name
            chip.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f)
            chip.setTextColor(context.themeColor(R.attr.hText))
            chip.isSingleLine = true
            chip.ellipsize = android.text.TextUtils.TruncateAt.MIDDLE
            chip.gravity = Gravity.CENTER_VERTICAL
            chip.minHeight = (44 * d).toInt()
            chip.setPadding(pad + 4, 0, pad + 6, 0)
            chip.setBackgroundResource(R.drawable.btn_secondary)
            val icon = context.getDrawable(if (a.ref == "local") R.drawable.ic_attach else R.drawable.ic_download)!!.mutate()
            icon.setTintList(ColorStateList.valueOf(context.themeColor(R.attr.hAccent)))
            chip.setCompoundDrawablesRelativeWithIntrinsicBounds(icon, null, null, null)
            chip.compoundDrawablePadding = pad
            chip.contentDescription = if (a.ref == "local") "보내는 파일 ${a.name}" else "${a.name} 내려받기"
            if (a.ref != "local" && onAttachment != null) {
                chip.isFocusable = true
                chip.setOnClickListener { onAttachment(a) }
                Motion.pressable(chip, depth = 0.95f)
            }
            chip.layoutParams = side(LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                topMargin = pad / 2
            })
            box.addView(chip)
        }
        return box
    }
}
