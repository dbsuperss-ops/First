package com.dbsuperss.aichatwidget

import android.content.ComponentName
import android.content.Context
import android.provider.Settings
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification

/**
 * Claude·ChatGPT 앱에 알림이 오면 위젯을 바로 새로고침한다.
 * 알림 내용은 읽지 않고, 어느 앱에서 왔는지만 본다.
 */
class AgentNotificationListener : NotificationListenerService() {
    override fun onNotificationPosted(sbn: StatusBarNotification) {
        val agent = agentFor(sbn.packageName) ?: return
        ChatWorker.refreshSoon(applicationContext, agent)
    }

    companion object {
        fun agentFor(pkg: String): Agent? = when {
            pkg.startsWith("com.anthropic.") -> Agent.DUET
            pkg.startsWith("com.openai.") -> Agent.DOTS
            else -> null
        }

        fun isEnabled(context: Context): Boolean {
            val me = ComponentName(context, AgentNotificationListener::class.java).flattenToString()
            return Settings.Secure.getString(context.contentResolver, "enabled_notification_listeners")
                ?.split(':')?.any { it == me } == true
        }
    }
}
