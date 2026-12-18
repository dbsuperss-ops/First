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
    fun organization(): String {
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
        // 저장해 둔 채널을 잃었어도(다시 로그인 등) 예전에 만든 home-widget 채널이 있으면 그것을 다시 쓴다
        findByName(org, WIDGET_NAME)?.let { (id, meta) ->
            store.duetChannel = id
            return id to meta
        }
        val created = try {
            createRoom(org, WIDGET_NAME)
        } catch (e: HttpError) {
            // 이름이 겹치는데 목록에서는 못 찾은 경우(목록 API가 다르게 동작): 다른 이름으로 새로 만든다
            if (e.status == 400 && e.message.orEmpty().contains("name", ignoreCase = true)) {
                val retry = runCatching { createRoom(org, "$WIDGET_NAME-${UUID.randomUUID().toString().take(4)}") }.getOrNull()
                if (retry != null) {
                    store.duetChannel = retry.getString("id")
                    return retry.getString("id") to retry
                }
            }
            throw IllegalStateException(
                "위젯용 Duet 채널을 만들지 못했어요(${e.message}). " +
                    "앱 설정에서 Duet 채널 주소(claude.ai/duet/chan_…)를 붙여 넣어 주세요."
            )
        }
        val id = created.getString("id")
        store.duetChannel = id
        return id to created
    }

    private fun createRoom(org: String, name: String): JSONObject = JSONObject(
        call(
            "/v1/code/aibo/rooms", "POST",
            JSONObject().put("name", name).put("client_request_id", UUID.randomUUID().toString()),
            org,
        )
    ).getJSONObject("channel")

    /** 이름이 같은 내 채널(보관·중지되지 않은 것). 목록을 못 읽으면 null. */
    private fun findByName(org: String, name: String): Pair<String, JSONObject>? {
        synchronized(Companion) { listCache = null } // 방금 만들어졌을 수도 있어 새로 읽는다
        val all = listDirect(org) ?: listFromGroups(org)
        return all.firstOrNull { (_, meta) ->
            meta.optString("name").trim().removePrefix("#").equals(name, ignoreCase = true) &&
                meta.isNull("archived_at") && meta.isNull("disabled_at")
        }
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
        // 위젯 채널은 반드시 읽는다(보낸 말의 답을 기다리는 곳)
        val (mine, working) = timeline(org, id, meta, null)
        val out = ArrayList(chronological(mine))
        // 다른 곳에서 Duet에 보낸 말도 보이게, 내 다른 Duet 채널의 최근 메시지를 함께 모은다
        for ((other, otherMeta) in otherChannels(org, id)) {
            runCatching {
                val name = otherMeta.optString("name").ifBlank { "Duet" }
                out += chronological(timeline(org, other, otherMeta, name).first)
            }
        }
        // 채널마다 시간순으로 맞춘 뒤 한데 모아 다시 시간순으로(같은 시각은 채널 안 순서 유지)
        val all = out.distinctBy { it.id }
        val merged = if (all.all { timeOrNull(it.time) != null }) all.sortedBy { timeOrNull(it.time) } else all.sortedBy { it.time }
        return Snapshot(merged.takeLast(KEEP), working, "$origin/duet/$id")
    }

    /** 한 채널의 최근 메시지. label이 있으면 다른 채널에서 온 말이라 앞에 #채널 이름을 붙인다. */
    private fun timeline(org: String, id: String, meta: JSONObject, label: String?): Pair<List<ChatMessage>, Boolean> {
        val agentId = meta.optString("agent_id")
        val limit = if (label == null) 32 else 16
        val data = JSONObject(call("/v1/code/channels/$id/timeline?limit=$limit", org = org)).getJSONArray("data")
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
                    val fid = listOf("file_uuid", "file_id", "uuid", "id").map { a.optString(it) }.firstOrNull { it.isNotEmpty() } ?: continue
                    val name = listOf("file_name", "name", "filename", "title").map { a.optString(it) }.firstOrNull { it.isNotEmpty() } ?: "첨부 파일"
                    files += Attachment(name, fid)
                }
            }
            if ((m.optJSONArray("open_decisions")?.length() ?: 0) > 0) text += "\n[승인을 기다려요. 앱에서 확인하세요]"
            if (files.isEmpty() && (m.optBoolean("has_attachments") || (m.optJSONArray("attached_outputs")?.length() ?: 0) > 0)) {
                text += "\n[첨부 결과가 있어요. 앱에서 확인하세요]"
            }
            if (text.isBlank() && files.isEmpty()) continue
            if (label != null) text = "#$label\n${text.trim()}"
            out += ChatMessage(m.getString("id"), !fromAgent, text.trim(), m.optString("created_at"), files, channel = if (label != null) id else null)
        }
        return out to working
    }

    /**
     * 위젯 채널 말고 내가 쓰는 Duet 채널들(최근 활동 순, 최대 [MAX_OTHERS]개).
     * 채널 목록은 비공식이라 두 가지 방법을 차례로 쓰고, 둘 다 안 되면 빈 목록. 목록은 10분 동안 재사용한다.
     */
    private fun otherChannels(org: String, widget: String): List<Pair<String, JSONObject>> {
        val now = System.currentTimeMillis()
        val cached = synchronized(Companion) { listCache?.takeIf { it.org == org && now - it.at < LIST_TTL_MS }?.list }
        val all = cached ?: (listDirect(org) ?: listFromGroups(org)).also { list ->
            synchronized(Companion) { listCache = ChannelList(org, now, list) }
        }
        return all.filter { (id, meta) ->
            id != widget && meta.isNull("archived_at") && meta.isNull("disabled_at")
        }.sortedByDescending { (_, meta) -> activity(meta) }.take(MAX_OTHERS)
    }

    /** GET /v1/code/channels (있으면) */
    private fun listDirect(org: String): List<Pair<String, JSONObject>>? = runCatching {
        val body = JSONObject(call("/v1/code/channels?limit=50", org = org))
        val arr = body.optJSONArray("data") ?: body.optJSONArray("channels") ?: return@runCatching null
        (0 until arr.length()).mapNotNull { i ->
            val c = arr.optJSONObject(i) ?: return@mapNotNull null
            val meta = c.optJSONObject("channel") ?: c
            val cid = meta.optString("id")
            if (CHANNEL.matches(cid)) cid to meta else null
        }
    }.getOrNull()?.takeIf { it.isNotEmpty() }

    /** 채널 묶음(사이드바 그룹)에 든 채널들. 채널마다 정보를 따로 읽는다. */
    private fun listFromGroups(org: String): List<Pair<String, JSONObject>> = runCatching {
        val groups = JSONObject(call("/v1/code/channel-groups", org = org)).optJSONArray("data") ?: return@runCatching emptyList()
        val ids = LinkedHashSet<String>()
        for (i in 0 until groups.length()) {
            val ch = groups.optJSONObject(i)?.optJSONArray("channel_ids") ?: continue
            for (j in 0 until ch.length()) ch.optString(j).takeIf { CHANNEL.matches(it) }?.let { ids += it }
        }
        ids.take(20).mapNotNull { cid ->
            runCatching { cid to JSONObject(call("/v1/code/channels/$cid", org = org)).getJSONObject("channel") }.getOrNull()
        }
    }.getOrDefault(emptyList())

    private fun activity(meta: JSONObject): String =
        listOf("last_message_at", "last_activity_at", "updated_at", "created_at").map { meta.optString(it) }.firstOrNull { it.isNotEmpty() }.orEmpty()

    companion object {
        private const val WIDGET_NAME = "home-widget"
        private val CHANNEL = Regex("^chan_[A-Za-z0-9]+$")
        private const val MAX_OTHERS = 5
        private const val KEEP = 60
        private const val LIST_TTL_MS = 10 * 60_000L
        private class ChannelList(val org: String, val at: Long, val list: List<Pair<String, JSONObject>>)
        private var listCache: ChannelList? = null
    }
}
