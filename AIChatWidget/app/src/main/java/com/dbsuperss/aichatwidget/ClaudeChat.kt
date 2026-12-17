package com.dbsuperss.aichatwidget

import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

/**
 * claude.ai 일반 대화(에이전트가 아닌 보통 채팅). 토론에서 Claude 토론자로 쓴다.
 * 토론 하나에 대화방 하나를 만들어 이어서 말한다. 비공식 웹 엔드포인트라 바뀌면 깨질 수 있다.
 */
class ClaudeChat(private val http: Http, private val store: Store) {
    private val origin = Agent.DUET.origin

    private fun call(path: String, method: String = "GET", body: JSONObject? = null, timeoutSec: Long = 45): String {
        try {
            return http.request(
                method, origin + path,
                mapOf("anthropic-version" to "2023-06-01", "Accept" to "text/event-stream, application/json"),
                body?.toString(), viaBrowser = true, timeoutSec = timeoutSec,
            )
        } catch (e: HttpError) {
            if (e.status == 401 || e.cloudflare || e.status in 300..399) throw SignInRequired(Agent.DUET)
            throw e
        }
    }

    /** 이 토론용 대화방(없으면 만든다) */
    private fun conversation(org: String, title: String): String {
        store.prefs.getString(KEY_CONV, null)?.let { return it }
        val id = UUID.randomUUID().toString()
        call(
            "/api/organizations/$org/chat_conversations", "POST",
            JSONObject().put("uuid", id).put("name", "Doets 토론: ${title.take(40)}"),
        )
        store.prefs.edit().putString(KEY_CONV, id).remove(KEY_PARENT).commit()
        return id
    }

    /**
     * 질문을 보내고 Claude의 답을 끝까지 받아 돌려준다.
     * keep()이 false면(그사이 라운드를 멈췄으면) 다음 질문의 부모 id를 남기지 않는다.
     */
    fun ask(prompt: String, title: String, keep: () -> Boolean = { true }): String {
        val org = DuetClient(http, store).organization()
        val conv = conversation(org, title)
        val body = JSONObject()
            .put("prompt", prompt)
            .put("timezone", java.util.TimeZone.getDefault().id)
            .put("attachments", JSONArray())
            .put("files", JSONArray())
            .put("rendering_mode", "messages")
        store.prefs.getString(KEY_PARENT, null)?.let { body.put("parent_message_uuid", it) }
        val stream = call("/api/organizations/$org/chat_conversations/$conv/completion", "POST", body, timeoutSec = 180)
        var text = parseStream(stream)
        // 마지막 답의 id를 다음 질문의 부모로(대화가 이어지게). 스트림에서 글을 못 뽑았으면 여기서 읽는다.
        runCatching {
            val msgs = JSONObject(call("/api/organizations/$org/chat_conversations/$conv?tree=True&rendering_mode=messages"))
                .getJSONArray("chat_messages")
            val last = (msgs.length() - 1 downTo 0).map { msgs.getJSONObject(it) }.firstOrNull { it.optString("sender") == "assistant" }
            if (last != null) {
                if (keep()) store.prefs.edit().putString(KEY_PARENT, last.getString("uuid")).apply()
                if (text.isBlank()) text = messageText(last)
            }
        }
        if (text.isBlank()) throw IllegalStateException("Claude의 답을 읽지 못했어요.")
        return text.trim()
    }

    companion object {
        private const val KEY_CONV = "debate_claude_conv"
        private const val KEY_PARENT = "debate_claude_parent"

        /** 새 토론을 시작할 때: 다음 질문은 새 대화방에서 */
        fun reset(store: Store) = store.prefs.edit().remove(KEY_CONV).remove(KEY_PARENT).apply()

        /** 서버가 보내는 이벤트 스트림에서 글만 모은다(옛 형식 completion, 새 형식 content_block_delta 둘 다). */
        fun parseStream(stream: String): String {
            val out = StringBuilder()
            for (line in stream.lineSequence()) {
                if (!line.startsWith("data:")) continue
                val o = runCatching { JSONObject(line.removePrefix("data:").trim()) }.getOrNull() ?: continue
                when (o.optString("type")) {
                    "completion" -> out.append(o.optString("completion"))
                    "content_block_delta" -> o.optJSONObject("delta")?.let { d ->
                        if (d.optString("type") == "text_delta" || d.has("text")) out.append(d.optString("text"))
                    }
                    "error" -> throw IllegalStateException("Claude: " + (o.optJSONObject("error")?.optString("message") ?: "오류"))
                }
            }
            return out.toString()
        }

        private fun messageText(m: JSONObject): String {
            m.optString("text").takeIf { it.isNotBlank() }?.let { return it }
            val parts = m.optJSONArray("content") ?: return ""
            return (0 until parts.length()).map { parts.getJSONObject(it) }
                .filter { it.optString("type") == "text" }.joinToString("\n") { it.optString("text") }
        }
    }
}
