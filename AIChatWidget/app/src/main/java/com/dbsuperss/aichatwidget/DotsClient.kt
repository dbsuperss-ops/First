package com.dbsuperss.aichatwidget

import android.util.Base64
import org.json.JSONObject
import java.net.URLEncoder
import java.util.UUID

/**
 * ChatGPT Dots 웹 엔드포인트 클라이언트.
 * 프로토콜 출처: github.com/beeper/chatgpt-dots (pkg/chatgpt/client.go)
 * 비공식이므로 ChatGPT가 바뀌면 깨질 수 있다.
 */
class DotsClient(private val http: Http) : AgentClient {
    companion object {
        const val MAX_FILE = 20 shl 20
    }

    private val origin = Agent.DOTS.origin
    private var token: String? = null
    private var account: String? = null
    private var room: String? = null
    private var dotMember: String? = null

    private fun enc(s: String) = URLEncoder.encode(s, "UTF-8")

    /** 로그인 쿠키로 짧게 사는 액세스 토큰을 받는다. */
    private fun auth() {
        if (token != null) return
        if (!http.hasCookie(origin, Agent.DOTS.sessionCookie)) throw SignInRequired(Agent.DOTS)
        val session = try {
            JSONObject(http.request("GET", "$origin/api/auth/session", viaBrowser = true))
        } catch (e: HttpError) {
            if (e.status == 401 || e.status == 403) throw SignInRequired(Agent.DOTS)
            throw e
        }
        val access = session.optString("accessToken")
        if (access.isEmpty()) throw SignInRequired(Agent.DOTS)
        val payload = access.split('.').getOrNull(1) ?: throw SignInRequired(Agent.DOTS)
        val claims = JSONObject(String(Base64.decode(payload, Base64.URL_SAFE or Base64.NO_PADDING or Base64.NO_WRAP)))
        account = claims.optJSONObject("https://api.openai.com/auth")?.optString("chatgpt_account_id")
        token = access
    }

    private fun authHeaders(): Map<String, String> {
        auth()
        val headers = mutableMapOf("Authorization" to "Bearer $token")
        account?.takeIf { it.isNotEmpty() }?.let {
            headers["ChatGPT-Account-Id"] = it
            headers["X-OpenAI-Expected-Account-Id"] = it
        }
        return headers
    }

    private fun api(path: String, method: String = "GET", body: JSONObject? = null): JSONObject {
        val headers = authHeaders()
        try {
            return JSONObject(http.request(method, "$origin/backend-api$path", headers, body?.toString(), viaBrowser = true))
        } catch (e: HttpError) {
            if (e.status == 401 || e.cloudflare) {
                token = null
                throw SignInRequired(Agent.DOTS)
            }
            if (e.status == 404 && path == "/tbo/primary") throw IllegalStateException("ChatGPT에서 사용할 Dot을 먼저 선택해 주세요.")
            throw e
        }
    }

    /** 기본(primary) Dot의 대화방과 Dot 참가자 ID를 찾는다. */
    private fun discover() {
        if (room != null && dotMember != null) return
        val sel = api("/tbo/primary").optJSONObject("selection")
        if (sel == null || !sel.optBoolean("available")) throw IllegalStateException("ChatGPT에서 사용할 Dot을 먼저 선택해 주세요.")
        val roomId = sel.getString("messaging_room_id")
        val aeon = sel.getString("aeon_id")
        val r = api("/messaging/rooms/${enc(roomId)}")
        val members = r.getJSONArray("members")
        for (i in 0 until members.length()) {
            val m = members.getJSONObject(i)
            if (m.optString("aeon_id") == aeon && m.optString("account_user_id").isNotEmpty()) {
                dotMember = m.getString("account_user_id")
            }
        }
        if (dotMember == null) throw IllegalStateException("Dot 대화방을 확인하지 못했어요.")
        room = roomId
    }

    override fun send(text: String, files: List<UploadFile>): String {
        discover()
        val refs = org.json.JSONArray()
        files.forEach { f ->
            if (f.bytes.size > MAX_FILE) throw IllegalStateException("${f.name}: 20MB까지만 보낼 수 있어요.")
            val res = JSONObject(
                http.upload(
                    "$origin/backend-api/messaging/rooms/${enc(room!!)}/files", authHeaders(), f,
                )
            )
            val id = res.optString("id").ifEmpty { throw IllegalStateException("파일 업로드를 확인하지 못했어요.") }
            refs.put(JSONObject().put("type", "file").put("file_id", id))
        }
        val requestId = UUID.randomUUID().toString()
        val content = JSONObject().put("text", text)
        if (refs.length() > 0) content.put("attachments", refs)
        val body = JSONObject()
            .put("content", content)
            .put("request_id", requestId)
            .put("idempotency_token", requestId)
        val m = api("/messaging/rooms/${enc(room!!)}/messages", "POST", body)
        return m.optString("id").ifEmpty { throw IllegalStateException("Dots가 메시지 수신을 확인하지 않았어요.") }
    }

    override fun download(attachment: Attachment): DownloadTarget {
        discover()
        val meta = api("/messaging/rooms/${enc(room!!)}/files/${enc(attachment.ref)}")
        val url = meta.optString("download_url")
        if (url.isEmpty()) throw IllegalStateException("아직 내려받을 수 없는 파일이에요. 잠시 후 다시 시도하세요.")
        val host = java.net.URL(url).host.lowercase()
        if (!host.endsWith(".oaiusercontent.com")) throw IllegalStateException("알 수 없는 저장소의 파일이에요.")
        // 서명된 주소라 쿠키나 토큰 없이 받는다
        return DownloadTarget(url, meta.optString("name").ifEmpty { attachment.name }, meta.optString("mime_type").ifEmpty { null }, emptyMap())
    }

    override fun fetch(): Snapshot {
        discover()
        val items = api("/messaging/rooms/${enc(room!!)}/messages?limit=32").getJSONArray("items")
        val out = ArrayList<ChatMessage>()
        for (i in 0 until items.length()) {
            val m = items.getJSONObject(i)
            if (!m.isNull("deleted_at")) continue
            // 옵션 선택 응답처럼 ChatGPT 앱에서도 숨기는 메시지는 건너뜀
            if (m.optJSONObject("message_metadata")?.optJSONObject("option_picker")?.has("selection") == true) continue
            val content = m.optJSONObject("content") ?: continue
            var text = content.optString("text").trim()
            val files = ArrayList<Attachment>()
            val atts = content.optJSONArray("attachments")
            if (atts != null) for (j in 0 until atts.length()) {
                val a = atts.optJSONObject(j) ?: continue
                when (a.optString("type")) {
                    "thread" -> text += "\n[작업 중이에요. 앱에서 확인하세요]"
                    "file" -> a.optString("file_id").takeIf { it.isNotEmpty() }?.let {
                        files += Attachment(a.optString("name").ifEmpty { a.optString("file_name").ifEmpty { "첨부 파일" } }, it)
                    }
                    "link" -> a.optString("url").takeIf { it.isNotEmpty() }?.let { text += "\n$it" }
                }
            }
            if (content.has("elicitation") && !content.isNull("elicitation")) text += "\n[승인을 기다려요. 앱에서 확인하세요]"
            if (text.isBlank() && files.isEmpty()) continue
            val fromDot = m.optString("account_user_id") == dotMember
            out += ChatMessage(m.getString("id"), !fromDot, text.trim(), m.optString("created_at"), files)
        }
        out.sortBy { parseTime(it.time) }
        // Dots는 "작업 중" 표시를 REST로 주지 않으므로 working=false. 대신 답장 안정 시간으로 판단.
        return Snapshot(out, false, "$origin/")
    }
}
