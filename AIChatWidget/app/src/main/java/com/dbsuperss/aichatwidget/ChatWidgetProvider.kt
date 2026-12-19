package com.dbsuperss.aichatwidget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.view.View
import android.widget.RemoteViews

/** 홈 화면 위젯: 전환 버튼, 스크롤되는 대화 목록, 입력창. */
class ChatWidgetProvider : AppWidgetProvider() {

    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        ChatWorker.schedulePeriodic(context)
        ids.forEach { manager.updateAppWidget(it, build(context, it)) }
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.S) {
            @Suppress("DEPRECATION")
            manager.notifyAppWidgetViewDataChanged(ids, R.id.conversation_list)
        }
    }

    // 크기가 바뀌거나 위젯이 지워지면 저장한 위젯 자리는 더는 맞지 않는다
    override fun onAppWidgetOptionsChanged(context: Context, manager: AppWidgetManager, id: Int, options: android.os.Bundle) {
        Store(context).widgetBounds = null
    }

    override fun onDisabled(context: Context) {
        ChatWorker.cancelPeriodic(context)
    }

    override fun onDeleted(context: Context, ids: IntArray) {
        Store(context).widgetBounds = null
    }

    override fun onReceive(context: Context, intent: Intent) {
        super.onReceive(context, intent)
        val store = Store(context)
        when (intent.action) {
            ACTION_SELECT -> {
                val pick = intent.getStringExtra(EXTRA_AGENT)
                if (pick == DEBATE) store.debate = true
                else {
                    store.debate = false
                    store.mode = Agent.valueOf(pick!!)
                }
                refreshAll(context)
            }
            ACTION_REFRESH -> {
                // 누르자마자 저장된 최신 내용으로 다시 그리고, 서버에서도 새로 받아 온다
                refreshAll(context)
                if (!store.debate) ChatWorker.refresh(context, store.mode)
            }
        }
    }

    companion object {
        const val ACTION_SELECT = "com.dbsuperss.aichatwidget.SELECT"
        const val ACTION_REFRESH = "com.dbsuperss.aichatwidget.REFRESH"
        const val EXTRA_AGENT = "agent"
        private const val DEBATE = "DEBATE"
        private const val FLAGS = PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE

        /**
         * 목록 항목 id. 메시지 id만 쓰면 답이 이어 써지거나 고쳐져도 런처가 같은 항목으로 보고
         * 예전 모습을 그대로 둔다. 내용까지 넣어 바뀐 항목은 새로 그리게 한다.
         */
        fun itemId(m: ChatMessage): Long = (m.id + "\u0001" + m.text + "\u0001" + m.attachments.size).hashCode().toLong()

        fun refreshAll(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, ChatWidgetProvider::class.java))
            if (ids.isEmpty()) return
            ids.forEach { manager.updateAppWidget(it, build(context, it)) }
            // Android 12 미만만 서비스에 목록을 다시 받아오라고 알린다(12+는 위에서 내용을 직접 담음)
            if (Build.VERSION.SDK_INT < Build.VERSION_CODES.S) {
                @Suppress("DEPRECATION")
                manager.notifyAppWidgetViewDataChanged(ids, R.id.conversation_list)
            }
        }

        private fun broadcast(context: Context, action: String, agent: String?, code: Int): PendingIntent {
            val i = Intent(context, ChatWidgetProvider::class.java).setAction(action)
            agent?.let { i.putExtra(EXTRA_AGENT, it) }
            return PendingIntent.getBroadcast(context, code, i, FLAGS)
        }

        fun build(context: Context, widgetId: Int): RemoteViews {
            val store = Store(context)
            val v = paint(context, store.theme, store.mode, store.debate, store.currentStatus(), store.debate && store.debateOpen && !store.debateRunning)

            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                // Android 12+: 목록 내용을 위젯에 바로 담는다(별도 서비스를 기다리지 않아 늦게 뜨거나 깜빡이지 않음)
                val items = RemoteViews.RemoteCollectionItems.Builder().setHasStableIds(true).setViewTypeCount(2)
                store.currentMessages().forEach { m ->
                    val row = item(context, store.theme, m)
                    row.setOnClickFillInIntent(R.id.item_root, Intent())
                    items.addItem(itemId(m), row)
                }
                v.setRemoteAdapter(R.id.conversation_list, items.build())
            } else {
                // 스크롤 목록: 위젯마다 따로 연결(서로 다른 Intent가 되도록 data에 id를 넣는다)
                val svc = Intent(context, WidgetListService::class.java)
                    .putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId)
                svc.data = Uri.parse(svc.toUri(Intent.URI_INTENT_SCHEME))
                @Suppress("DEPRECATION")
                v.setRemoteAdapter(R.id.conversation_list, svc)
            }
            v.setEmptyView(R.id.conversation_list, R.id.conversation_empty)

            for (agent in Agent.entries) {
                val id = if (agent == Agent.DUET) R.id.tab_duet else R.id.tab_dots
                v.setOnClickPendingIntent(id, broadcast(context, ACTION_SELECT, agent.name, agent.ordinal + 1))
            }
            v.setOnClickPendingIntent(R.id.tab_debate, broadcast(context, ACTION_SELECT, DEBATE, 5))
            v.setOnClickPendingIntent(R.id.btn_refresh, broadcast(context, ACTION_REFRESH, null, 10))
            val open = Intent(Intent.ACTION_VIEW, Uri.parse(store.openUrl(store.mode)))
            v.setOnClickPendingIntent(R.id.btn_open, PendingIntent.getActivity(context, 20 + store.mode.ordinal, open, FLAGS))
            val settings = Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            v.setOnClickPendingIntent(R.id.btn_settings, PendingIntent.getActivity(context, 25, settings, FLAGS))

            // 위젯 빈 곳·입력창을 누르면 위젯 전체가 눌린 것으로 처리된다.
            // 그러면 런처가 위젯 전체의 화면 위치(sourceBounds)를 넘겨 주고, 대화창이 그 자리에서 펼쳐진다.
            val chat = Intent(context, ChatActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK)
                .putExtra(ChatActivity.EXTRA_FROM_WIDGET, true)
            v.setOnClickPendingIntent(android.R.id.background, PendingIntent.getActivity(context, 30, chat, FLAGS))
            // 목록 항목 클릭 템플릿(가변이어야 항목별 fill-in이 붙는다)
            val template = PendingIntent.getActivity(
                context, 31,
                Intent(context, ChatActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                    .putExtra(ChatActivity.EXTRA_FROM_WIDGET, true).putExtra(ChatActivity.EXTRA_FROM_ITEM, true),
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_MUTABLE,
            )
            v.setPendingIntentTemplate(R.id.conversation_list, template)
            return v
        }

        /** 테마에 맞게 위젯을 칠한다(클릭 연결 없이). 렌더링 테스트에서도 쓴다. */
        fun paint(context: Context, theme: UiTheme, mode: Agent, debate: Boolean, status: String, between: Boolean = false): RemoteViews {
            val skin = theme.widget
            val v = RemoteViews(context.packageName, R.layout.widget_chat)
            val text = context.getColor(skin.text)
            val muted = context.getColor(skin.muted)
            v.setInt(android.R.id.background, "setBackgroundResource", skin.bg)
            v.setInt(R.id.seg_track, "setBackgroundResource", skin.track)
            val iconPx = (30 * context.resources.displayMetrics.density).toInt()
            for (agent in Agent.entries) {
                val duet = agent == Agent.DUET
                val tab = if (duet) R.id.tab_duet else R.id.tab_dots
                val icon = if (duet) R.id.icon_duet else R.id.icon_dots
                val label = if (duet) R.id.label_duet else R.id.label_dots
                val selected = !debate && agent == mode
                v.setInt(tab, "setBackgroundResource", if (selected) skin.selected else skin.idle)
                v.setTextColor(label, if (selected) context.getColor(skin.onAccent) else text)
                // 설치된 앱 아이콘이 있으면 로고만, 없으면 글자 이름
                val logo = AppIcons.bitmap(context, agent, iconPx)
                if (logo != null) {
                    v.setImageViewBitmap(icon, logo)
                    v.setInt(icon, "setImageAlpha", if (selected) 255 else 130)
                    v.setViewVisibility(icon, View.VISIBLE)
                    v.setViewVisibility(label, View.GONE)
                } else {
                    v.setViewVisibility(icon, View.GONE)
                    v.setViewVisibility(label, View.VISIBLE)
                }
            }
            // 토론 탭: 두 로고를 합친 아이콘
            v.setInt(R.id.tab_debate, "setBackgroundResource", if (debate) skin.selected else skin.idle)
            v.setTextColor(R.id.label_debate, if (debate) context.getColor(skin.onAccent) else text)
            val both = AppIcons.debateBitmap(context, iconPx)
            if (both != null) {
                v.setImageViewBitmap(R.id.icon_debate, both)
                v.setInt(R.id.icon_debate, "setImageAlpha", if (debate) 255 else 130)
                v.setViewVisibility(R.id.icon_debate, View.VISIBLE)
                v.setViewVisibility(R.id.label_debate, View.GONE)
            } else {
                v.setViewVisibility(R.id.icon_debate, View.GONE)
                v.setViewVisibility(R.id.label_debate, View.VISIBLE)
            }
            for (id in listOf(R.id.btn_refresh, R.id.btn_open, R.id.btn_settings)) {
                v.setInt(id, "setBackgroundResource", skin.icon)
                v.setInt(id, "setColorFilter", muted)
                // 토론은 한 앱의 대화가 아니라서 새로고침·앱 열기가 없다
                v.setViewVisibility(id, if (debate) View.GONE else View.VISIBLE)
            }
            // 입력창은 테마와 상관없이 같은 그라데이션이라 글자색도 고정
            v.setTextColor(R.id.input_hint, context.getColor(R.color.bar_hint))
            v.setTextViewText(R.id.input_hint, when {
                between -> "다음 라운드 또는 마무리"
                debate -> "토론 주제 입력"
                else -> "${mode.label}에게 메시지"
            })
            v.setTextColor(R.id.conversation_empty, muted)
            v.setTextViewText(
                R.id.conversation_empty,
                if (debate) "입력창을 눌러 주제를 주면 Claude와 ChatGPT가 토론하고 Duet이 사회를 봐요." else "아래 입력창을 눌러 ${mode.label}와 대화를 시작하세요.",
            )
            v.setTextViewText(R.id.status, status)
            v.setTextColor(R.id.status, context.getColor(skin.accent))
            v.setViewVisibility(R.id.status, if (status.isEmpty()) View.GONE else View.VISIBLE)
            return v
        }

        /** 목록의 한 줄. 렌더링 테스트에서도 쓴다. */
        fun item(context: Context, theme: UiTheme, m: ChatMessage): RemoteViews {
            val skin = theme.widget
            // 토론에서는 ChatGPT가 오른쪽, Claude와 사회는 왼쪽
            val right = if (m.speaker != null) m.speaker == Speaker.GPT else m.fromMe
            val v = RemoteViews(context.packageName, if (right) R.layout.widget_item_me else R.layout.widget_item_agent)
            v.setInt(R.id.item_text, "setBackgroundResource", if (m.fromMe) skin.bubbleMe else skin.bubbleAgent)
            v.setTextColor(R.id.item_text, context.getColor(skin.text))
            v.setTextViewText(R.id.item_text, ChatBubbles.label(m))
            return v
        }
    }
}
