package com.dbsuperss.aichatwidget

import android.content.Context
import android.content.Intent
import android.widget.RemoteViews
import android.widget.RemoteViewsService

/** 위젯의 스크롤 목록에 최근 대화를 공급한다. */
class WidgetListService : RemoteViewsService() {
    override fun onGetViewFactory(intent: Intent): RemoteViewsFactory = Factory(applicationContext)

    private class Factory(private val context: Context) : RemoteViewsFactory {
        private var items: List<ChatMessage> = emptyList()
        private var theme = UiTheme.REFRACT

        override fun onCreate() = Unit
        override fun onDataSetChanged() {
            val store = Store(context)
            theme = store.theme
            items = store.messages(store.mode)
        }
        override fun onDestroy() = Unit
        override fun getCount() = items.size
        override fun getViewAt(position: Int): RemoteViews {
            val v = ChatWidgetProvider.item(context, theme, items[position])
            v.setOnClickFillInIntent(R.id.item_root, Intent())
            return v
        }
        override fun getLoadingView(): RemoteViews? = null
        override fun getViewTypeCount() = 2
        override fun getItemId(position: Int) = items[position].id.hashCode().toLong()
        override fun hasStableIds() = true
    }
}
