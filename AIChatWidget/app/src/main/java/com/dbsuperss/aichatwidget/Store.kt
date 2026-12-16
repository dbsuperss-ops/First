package com.dbsuperss.aichatwidget

import android.content.Context
import android.content.SharedPreferences
import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.time.OffsetDateTime

fun parseTime(s: String): Instant =
    runCatching { OffsetDateTime.parse(s).toInstant() }.getOrNull()
        ?: runCatching { Instant.parse(s) }.getOrNull()
        ?: Instant.EPOCH

/** 위젯·팝업이 함께 보는 로컬 상태(현재 모드, 최근 대화, 진행 상태). */
class Store(context: Context) {
    val prefs: SharedPreferences = context.getSharedPreferences("chat", Context.MODE_PRIVATE)

    var mode: Agent
        get() = runCatching { Agent.valueOf(prefs.getString("mode", null)!!) }.getOrDefault(Agent.DUET)
        set(v) = prefs.edit().putString("mode", v.name).apply()

    var theme: UiTheme
        get() = runCatching { UiTheme.valueOf(prefs.getString("theme", null)!!) }.getOrDefault(UiTheme.REFRACT)
        set(v) = prefs.edit().putString("theme", v.name).apply()

    /** 마지막으로 알려진 위젯의 화면 위치("l,t,r,b"). 목록 항목을 눌렀을 때 위젯 전체 자리를 알기 위해. */
    var widgetBounds: android.graphics.Rect?
        get() = prefs.getString("widget_bounds", null)?.split(',')?.mapNotNull { it.toIntOrNull() }
            ?.takeIf { it.size == 4 }?.let { android.graphics.Rect(it[0], it[1], it[2], it[3]) }
        set(v) = prefs.edit().putString("widget_bounds", v?.let { "${it.left},${it.top},${it.right},${it.bottom}" }).apply()

    var duetOrg: String?
        get() = prefs.getString("duet_org", null)
        set(v) = prefs.edit().putString("duet_org", v).apply()

    var duetChannel: String?
        get() = prefs.getString("duet_channel", null)
        set(v) = prefs.edit().putString("duet_channel", v).apply()

    /** 설정에서 직접 입력한 Duet 채널(chan_…). 로그인을 다시 해도 유지된다. */
    var duetManualChannel: String?
        get() = prefs.getString("duet_manual_channel", null)
        set(v) = prefs.edit().putString("duet_manual_channel", v).apply()

    fun messages(agent: Agent): List<ChatMessage> {
        val arr = JSONArray(prefs.getString("msgs_${agent.name}", "[]"))
        return (0 until arr.length()).map {
            val o = arr.getJSONObject(it)
            val atts = o.optJSONArray("files")
            ChatMessage(
                o.getString("id"), o.getBoolean("me"), o.getString("text"), o.optString("time"),
                if (atts == null) emptyList() else (0 until atts.length()).map { i ->
                    val a = atts.getJSONObject(i)
                    Attachment(a.getString("name"), a.getString("ref"))
                },
            )
        }
    }

    fun setMessages(agent: Agent, list: List<ChatMessage>) {
        val arr = JSONArray()
        list.takeLast(30).forEach {
            val files = JSONArray()
            it.attachments.forEach { a -> files.put(JSONObject().put("name", a.name).put("ref", a.ref)) }
            arr.put(JSONObject().put("id", it.id).put("me", it.fromMe).put("text", it.text).put("time", it.time).put("files", files))
        }
        prefs.edit().putString("msgs_${agent.name}", arr.toString()).apply()
    }

    /** 진행 상태 문구: "보내는 중…", "생각하는 중…", 오류 문구, 또는 빈 문자열 */
    fun status(agent: Agent): String = prefs.getString("status_${agent.name}", "") ?: ""
    fun setStatus(agent: Agent, s: String) = prefs.edit().putString("status_${agent.name}", s).apply()

    fun openUrl(agent: Agent): String = prefs.getString("url_${agent.name}", agent.origin) ?: agent.origin
    fun setOpenUrl(agent: Agent, url: String) = prefs.edit().putString("url_${agent.name}", url).apply()

    fun clearSession(agent: Agent) {
        val e = prefs.edit().remove("msgs_${agent.name}").remove("status_${agent.name}")
        if (agent == Agent.DUET) e.remove("duet_org").remove("duet_channel")
        e.apply()
    }
}
