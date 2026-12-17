package com.dbsuperss.aichatwidget

import android.content.Context
import android.content.SharedPreferences
import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.time.OffsetDateTime

fun parseTime(s: String): Instant = timeOrNull(s) ?: Instant.EPOCH

/**
 * 서버마다 다른 시각 형식을 읽는다: ISO(…T…Z, +09:00), 날짜와 시간 사이 공백, +00 같은 짧은 시간대,
 * 숫자(초·밀리초). 못 읽으면 null.
 */
fun timeOrNull(raw: String): Instant? {
    val s = raw.trim()
    if (s.isEmpty()) return null
    s.toLongOrNull()?.let { n -> return if (n > 100_000_000_000L) Instant.ofEpochMilli(n) else Instant.ofEpochSecond(n) }
    s.toDoubleOrNull()?.let { d -> return Instant.ofEpochMilli((d * 1000).toLong()) }
    var t = s.replace(' ', 'T')
    if (Regex("[+-]\\d{2}$").containsMatchIn(t)) t += ":00"
    return runCatching { OffsetDateTime.parse(t).toInstant() }.getOrNull()
        ?: runCatching { Instant.parse(t) }.getOrNull()
        ?: runCatching { java.time.LocalDateTime.parse(t).toInstant(java.time.ZoneOffset.UTC) }.getOrNull()
}

/**
 * 시간 순서(오래된 것 → 새것)로 정렬한다.
 * 모든 시각을 읽을 수 있으면 실제 시간으로, 하나라도 못 읽으면 글자 그대로(ISO 형식은 글자 순서가 곧 시간 순서) 비교한다.
 * 서버가 최신 것부터 주는 경우가 있어서, 같은 시각인 메시지(한 답을 여러 조각으로 보낸 경우)도
 * 서버가 보낸 순서를 거꾸로 따라가지 않도록 먼저 오래된 순으로 뒤집은 뒤 안정 정렬한다.
 */
fun chronological(list: List<ChatMessage>): List<ChatMessage> {
    if (list.size < 2) return list
    val times = list.map { timeOrNull(it.time) }
    val cmp: Comparator<ChatMessage> = if (times.all { it != null }) compareBy { timeOrNull(it.time) } else compareBy { it.time }
    val newestFirst = cmp.compare(list.first(), list.last()) > 0
    return (if (newestFirst) list.asReversed() else list).sortedWith(cmp)
}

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

    fun messages(agent: Agent): List<ChatMessage> = load("msgs_${agent.name}")
    fun setMessages(agent: Agent, list: List<ChatMessage>) = save("msgs_${agent.name}", list)

    // ---------- 토론 ----------

    /** 지금 보는 화면이 토론인지(아니면 mode의 에이전트와 대화) */
    var debate: Boolean
        get() = prefs.getBoolean("debate", false)
        set(v) = prefs.edit().putBoolean("debate", v).apply()

    /** 지금 한 라운드(Duet → Dots)가 진행 중인지 */
    var debateRunning: Boolean
        get() = prefs.getBoolean("debate_running", false)
        set(v) = prefs.edit().putBoolean("debate_running", v).apply()

    /** 주제가 정해졌고 아직 마무리되지 않은 토론이 있는지(라운드 사이에 '다음 라운드'를 기다리는 동안도 true) */
    var debateOpen: Boolean
        get() = prefs.getBoolean("debate_open", false)
        set(v) = prefs.edit().putBoolean("debate_open", v).apply()

    /** 지금(또는 마지막으로) 진행한 라운드 번호, 1부터 */
    var debateRound: Int
        get() = prefs.getInt("debate_round", 0)
        set(v) = prefs.edit().putInt("debate_round", v).apply()

    /** 이번 라운드가 결론을 말하는 마무리 라운드인지 */
    var debateFinal: Boolean
        get() = prefs.getBoolean("debate_final", false)
        set(v) = prefs.edit().putBoolean("debate_final", v).apply()

    /** 새 토론·새 라운드마다 바뀌는 번호. 멈춘 뒤 늦게 끝난 작업이 상태를 덮어쓰지 못하게 한다. */
    var debateGen: Long
        get() = prefs.getLong("debate_gen", 0)
        set(v) = prefs.edit().putLong("debate_gen", v).commit().let { }

    fun debateMessages(): List<ChatMessage> = load("msgs_DEBATE")
    fun setDebateMessages(list: List<ChatMessage>) = save("msgs_DEBATE", list, keep = 60)
    fun debateStatus(): String = prefs.getString("status_DEBATE", "") ?: ""
    fun setDebateStatus(s: String) = prefs.edit().putString("status_DEBATE", s).apply()

    /** 위젯·대화창이 지금 보여줄 대화와 상태 */
    fun currentMessages(): List<ChatMessage> = if (debate) debateMessages() else messages(mode)
    fun currentStatus(): String = if (debate) debateStatus() else status(mode)

    private fun load(key: String): List<ChatMessage> {
        val arr = JSONArray(prefs.getString(key, "[]"))
        return (0 until arr.length()).map {
            val o = arr.getJSONObject(it)
            val atts = o.optJSONArray("files")
            ChatMessage(
                o.getString("id"), o.getBoolean("me"), o.getString("text"), o.optString("time"),
                if (atts == null) emptyList() else (0 until atts.length()).map { i ->
                    val a = atts.getJSONObject(i)
                    Attachment(a.getString("name"), a.getString("ref"))
                },
                o.optString("who").takeIf { it.isNotEmpty() }?.let { runCatching { Speaker.valueOf(it) }.getOrNull() },
            )
        }
    }

    private fun save(key: String, list: List<ChatMessage>, keep: Int = 30) {
        val arr = JSONArray()
        list.takeLast(keep).forEach {
            val files = JSONArray()
            it.attachments.forEach { a -> files.put(JSONObject().put("name", a.name).put("ref", a.ref)) }
            val o = JSONObject().put("id", it.id).put("me", it.fromMe).put("text", it.text).put("time", it.time).put("files", files)
            it.speaker?.let { w -> o.put("who", w.name) }
            arr.put(o)
        }
        prefs.edit().putString(key, arr.toString()).apply()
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
