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
        // anthropic-version이 없으면 채널 API가 400을 돌려준다(agent-tincan 참고)
        val headers = mutableMapOf("anthropic-version" to "2023-06-01")
        org?.let { headers["x-organization-uuid"] = it }
        try {
            // 로그인한 그 브라우저(WebView) 안에서 보내야 claude.ai 보안 검사를 안정적으로 통과한다
            return http.request(method, origin + path, headers, body?.toString(), viaBrowser = true)
        } catch (e: HttpError) {
            if (e.status == 401 || e.cloudflare || e.status in 300..399) throw SignInRequired(Agent.DUET)
            throw e
        }
    }

    /** 채팅 기능이 있는 조직을 고른다(agent-tincan과 같은 방식). */
    private fun organization(): String {
        store.duetOrg?.let { return it }
        if (!http.hasCookie(origin, Agent.DUET.sessionCookie)) throw SignInRequired(Agent.DUET)
        val orgs = JSONArray(call("/api/organizations"))
        if (orgs.length() == 0) throw SignInRequired(Agent.DUET)
        var pick: JSONObject? = null
        for (i in 0 until orgs.length()) {
            val org = orgs.getJSONObject(i)
            val caps = org.optJSONArray("capabilities")?.toString() ?: ""
            if (caps.contains("\"chat\"")) { pick = org; break }
        }
        val uuid = (pick ?: orgs.getJSONObject(0)).getString("uuid")
        store.duetOrg = uuid
        return uuid
    }

    /** 위젯 전용 비공개 채널(없으면 만든다). */
    private fun channel(org: String): Pair<String, JSONObject> {
        // 사용자가 설정에서 직접 지정한 채널이 있으면 그것을 쓴다
        store.duetManualChannel?.let { id ->
            val meta = try {
                JSONObject(call("/v1/code/channels/$id", org = org)).getJSONObject("channel")
            } catch (e: HttpError) {
                throw IllegalStateException("설정한 Duet 채널을 열 수 없어요(${e.message}).")
            }
            return id to meta
        }
        store.duetChannel?.let { id ->
            try {
                val meta = JSONObject(call("/v1/code/channels/$id", org = org)).getJSONObject("channel")
                if (meta.isNull("archived_at")) return id to meta
            } catch (e: HttpError) {
                if (e.status != 404 && e.status != 403) throw e
            }
        }
        val created = try {
            JSONObject(
                call(
                    "/v1/code/aibo/rooms", "POST",
                    JSONObject().put("name", "home-widget").put("client_request_id", UUID.randomUUID().toString()),
                    org,
                )
            ).getJSONObject("channel")
        } catch (e: HttpError) {
            throw IllegalStateException(
                "위젯용 Duet 채널을 만들지 못했어요(${e.message}). " +
                    "앱 설정에서 Duet 채널 주소(claude.ai/duet/chan_…)를 붙여 넣어 주세요."
            )
        }
        val id = created.getString("id")
        store.duetChannel = id
        return id to created
    }

    override fun send(text: String, files: List<UploadFile>): String {
        if (files.isNotEmpty()) {
            // 알려진 비공식 연동 어디에도 Duet 파일 업로드 방식이 없다
            throw UnsupportedFeature("Duet에는 아직 위젯에서 파일을 보낼 수 없어요. 앱에서 열기로 보내 주세요.")
        }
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

    /** claude.ai 파일 미리보기 주소(agent-tincan 참고). Duet 첨부에도 통하는지는 실험적. */
    override fun download(attachment: Attachment): DownloadTarget {
        val org = organization()
        return DownloadTarget(
            "$origin/api/$org/files/${java.net.URLEncoder.encode(attachment.ref, "UTF-8")}/preview",
            attachment.name, null, http.browserHeaders(origin),
        )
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
            val files = ArrayList<Attachment>()
            m.optJSONArray("attachments")?.let { arr ->
                for (j in 0 until arr.length()) {
                    val a = arr.optJSONObject(j) ?: continue
                    val id = listOf("file_uuid", "file_id", "uuid", "id").map { a.optString(it) }.firstOrNull { it.isNotEmpty() } ?: continue
                    val name = listOf("file_name", "name", "filename", "title").map { a.optString(it) }.firstOrNull { it.isNotEmpty() } ?: "첨부 파일"
                    files += Attachment(name, id)
                }
            }
            if ((m.optJSONArray("open_decisions")?.length() ?: 0) > 0) text += "\n[승인을 기다려요. 앱에서 확인하세요]"
            if (files.isEmpty() && (m.optBoolean("has_attachments") || (m.optJSONArray("attached_outputs")?.length() ?: 0) > 0)) {
                text += "\n[첨부 결과가 있어요. 앱에서 확인하세요]"
            }
            if (text.isBlank() && files.isEmpty()) continue
            out += ChatMessage(m.getString("id"), !fromAgent, text.trim(), m.optString("created_at"), files)
        }
        out.sortBy { it.time }
        return Snapshot(out, working, "$origin/duet/$id")
    }
}
