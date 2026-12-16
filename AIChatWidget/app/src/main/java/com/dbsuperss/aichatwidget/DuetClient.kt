package com.dbsuperss.aichatwidget

import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

/**
 * Claude Duet 웹 엔드포인트 클라이언트.
 * 프로토콜 출처: github.com/heterodoxin/claude-duet-proxy (duet-http.mjs, duet.mjs)
 * 비공식이므로 Duet이 바뀌면 깨질 수 있다.
 */
class DuetClient(private val http: Http, private val store: Store) : AgentClient {
    private val origin = Agent.DUET.origin

    private fun call(path: String, method: String = "GET", body: JSONObject? = null, org: String? = null): String {
        val headers = mutableMapOf("anthropic-version" to "2023-06-01")
        org?.let { headers["x-organization-uuid"] = it }
        if (method != "GET") headers["Origin"] = origin
        try {
            return http.request(method, origin + path, headers, body?.toString())
        } catch (e: HttpError) {
            if (e.status == 401 || e.cloudflare || e.status in 300..399) throw SignInRequired(Agent.DUET)
            throw e
        }
    }

    /** Duet 채널을 쓸 수 있는 조직을 찾는다. */
    private fun organization(): String {
        store.duetOrg?.let { return it }
        if (!http.hasCookie(origin, Agent.DUET.sessionCookie)) throw SignInRequired(Agent.DUET)
        val orgs = JSONArray(call("/api/organizations"))
        for (i in 0 until orgs.length()) {
            val org = orgs.getJSONObject(i)
            val caps = org.optJSONArray("capabilities")?.toString() ?: ""
            if (!caps.contains("\"chat\"")) continue
            val uuid = org.getString("uuid")
            try {
                call("/v1/code/aibo/project", "POST", JSONObject().put("find_only", true), uuid)
                store.duetOrg = uuid
                return uuid
            } catch (e: HttpError) {
                if (e.status != 403 && e.status != 404) throw e
            }
        }
        throw IllegalStateException("이 Claude 계정에서 Duet을 찾지 못했어요.")
    }

    /** 위젯 전용 비공개 채널(없으면 만든다). */
    private fun channel(org: String): Pair<String, JSONObject> {
        store.duetChannel?.let { id ->
            try {
                val meta = JSONObject(call("/v1/code/channels/$id", org = org)).getJSONObject("channel")
                if (meta.isNull("archived_at")) return id to meta
            } catch (e: HttpError) {
                if (e.status != 404 && e.status != 403) throw e
            }
        }
        val created = JSONObject(
            call(
                "/v1/code/aibo/rooms", "POST",
                JSONObject().put("name", "home-widget").put("client_request_id", UUID.randomUUID().toString()),
                org,
            )
        ).getJSONObject("channel")
        val id = created.getString("id")
        store.duetChannel = id
        return id to created
    }

    override fun send(text: String): String {
        val org = organization()
        val (id, _) = channel(org)
        val sent = JSONObject(
            call(
                "/v1/code/channels/$id/messages", "POST",
                JSONObject()
                    .put("body", text)
                    .put("client_message_id", UUID.randomUUID().toString())
                    .put("shown_text", JSONObject().put("whole", true)),
                org,
            )
        )
        return sent.getString("message_id")
    }

    override fun fetch(): Snapshot {
        val org = organization()
        val (id, meta) = channel(org)
        val agentId = meta.optString("agent_id")
        val data = JSONObject(call("/v1/code/channels/$id/timeline?limit=32", org = org)).getJSONArray("data")
        val out = ArrayList<ChatMessage>()
        var working = false
        for (i in 0 until data.length()) {
            val m = data.getJSONObject(i)
            if (m.optBoolean("in_timeline", true).not() || m.optBoolean("server_notice", false)) continue
            if (m.optBoolean("thread_any_session_working", false)) working = true
            val fromAgent = m.optString("author_agent_id") == agentId && agentId.isNotEmpty()
            var text = m.optString("body").trim()
            if ((m.optJSONArray("open_decisions")?.length() ?: 0) > 0) text += "\n[승인 대기 중 · '앱에서 열기'로 확인]"
            if (m.optBoolean("has_attachments") || (m.optJSONArray("attached_outputs")?.length() ?: 0) > 0) {
                text += "\n[첨부 결과 있음 · '앱에서 열기'로 확인]"
            }
            if (text.isBlank()) continue
            out += ChatMessage(m.getString("id"), !fromAgent, text.trim(), m.optString("created_at"))
        }
        out.sortBy { it.time }
        return Snapshot(out, working, "$origin/duet/$id")
    }
}
