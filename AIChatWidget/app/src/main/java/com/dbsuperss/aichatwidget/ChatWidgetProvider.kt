package com.dbsuperss.aichatwidget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.Typeface
import android.net.Uri
import android.text.SpannableStringBuilder
import android.text.Spanned
import android.text.style.ForegroundColorSpan
import android.text.style.StyleSpan
import android.widget.RemoteViews

/** 홈 화면 위젯: 상단 전환 버튼 + 최근 대화 + 입력창. */
class ChatWidgetProvider : AppWidgetProvider() {

    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        ids.forEach { manager.updateAppWidget(it, build(context)) }
    }

    override fun onReceive(context: Context, intent: Intent) {
        super.onReceive(context, intent)
        val store = Store(context)
        when (intent.action) {
            ACTION_SELECT -> {
                val agent = Agent.valueOf(intent.getStringExtra(EXTRA_AGENT)!!)
                store.mode = agent
                refreshAll(context)
            }
            ACTION_REFRESH -> ChatWorker.refresh(context, store.mode)
        }
    }

    companion object {
        const val ACTION_SELECT = "com.dbsuperss.aichatwidget.SELECT"
        const val ACTION_REFRESH = "com.dbsuperss.aichatwidget.REFRESH"
        const val EXTRA_AGENT = "agent"

        fun refreshAll(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, ChatWidgetProvider::class.java))
            if (ids.isEmpty()) return
            val views = build(context)
            ids.forEach { manager.updateAppWidget(it, views) }
        }

        private fun broadcast(context: Context, action: String, agent: Agent?, code: Int): PendingIntent {
            val i = Intent(context, ChatWidgetProvider::class.java).setAction(action)
            agent?.let { i.putExtra(EXTRA_AGENT, it.name) }
            return PendingIntent.getBroadcast(context, code, i, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        }

        fun build(context: Context): RemoteViews {
            val store = Store(context)
            val mode = store.mode
            val v = RemoteViews(context.packageName, R.layout.widget_chat)

            // 전환 버튼
            for ((agent, id) in listOf(Agent.DUET to R.id.tab_duet, Agent.DOTS to R.id.tab_dots)) {
                val selected = agent == mode
                v.setInt(id, "setBackgroundResource", if (selected) R.drawable.tab_selected else R.drawable.tab_idle)
                v.setTextColor(id, context.getColor(if (selected) R.color.tab_text_selected else R.color.tab_text_idle))
                v.setOnClickPendingIntent(id, broadcast(context, ACTION_SELECT, agent, agent.ordinal + 1))
            }
            v.setOnClickPendingIntent(R.id.btn_refresh, broadcast(context, ACTION_REFRESH, null, 10))

            val open = Intent(Intent.ACTION_VIEW, Uri.parse(store.openUrl(mode)))
            v.setOnClickPendingIntent(
                R.id.btn_open,
                PendingIntent.getActivity(context, 20 + mode.ordinal, open, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE),
            )

            // 대화 내용
            val msgs = store.messages(mode)
            v.setTextViewText(
                R.id.conversation,
                if (msgs.isEmpty()) "아래 입력창을 눌러 ${mode.label}와 대화를 시작하세요." else conversationText(context, mode, msgs),
            )
            val status = store.status(mode)
            v.setTextViewText(R.id.status, status)
            v.setViewVisibility(R.id.status, if (status.isEmpty()) android.view.View.GONE else android.view.View.VISIBLE)

            // 입력창 → 위젯 위에 뜨는 대화 팝업
            v.setTextViewText(R.id.input_hint, "${mode.label}에게 메시지…")
            val chat = Intent(context, ChatActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK)
            val chatPi = PendingIntent.getActivity(context, 30, chat, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
            v.setOnClickPendingIntent(R.id.input_hint, chatPi)
            v.setOnClickPendingIntent(R.id.conversation, chatPi)
            return v
        }

        private fun conversationText(context: Context, mode: Agent, msgs: List<ChatMessage>): CharSequence {
            val sb = SpannableStringBuilder()
            val accent = context.getColor(R.color.accent)
            val muted = context.getColor(R.color.text_muted)
            msgs.takeLast(6).forEach { m ->
                if (sb.isNotEmpty()) sb.append("\n\n")
                val who = if (m.fromMe) "나" else if (mode == Agent.DUET) "Duet" else "Dot"
                val start = sb.length
                sb.append(who).append("  ")
                sb.setSpan(StyleSpan(Typeface.BOLD), start, start + who.length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
                sb.setSpan(ForegroundColorSpan(if (m.fromMe) muted else accent), start, start + who.length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
                sb.append(if (m.text.length > 400) m.text.take(400) + "…" else m.text)
            }
            // 위젯 높이가 한정돼 있으니 최근 부분만
            return if (sb.length > 1200) sb.subSequence(sb.length - 1200, sb.length) else sb
        }
    }
}
