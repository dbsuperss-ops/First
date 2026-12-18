package com.dbsuperss.aichatwidget

/** 위젯에서 번갈아 쓰는 두 에이전트. */
enum class Agent(
    val label: String,
    val origin: String,
    val loginUrl: String,
    /** 로그인되었는지 확인할 쿠키 이름 */
    val sessionCookie: String,
) {
    DUET("Claude Duet", "https://claude.ai", "https://claude.ai/login", "sessionKey"),
    DOTS("ChatGPT Dots", "https://chatgpt.com", "https://chatgpt.com/auth/login", "__Secure-next-auth.session-token");

    fun other(): Agent = if (this == DUET) DOTS else DUET

    fun client(http: Http, store: Store): AgentClient = when (this) {
        DUET -> DuetClient(http, store)
        DOTS -> DotsClient(http)
    }
}

/** 메시지에 붙은 파일. ref는 서비스가 파일을 찾는 값(Dots: file_id, Duet: 파일 ID). */
data class Attachment(val name: String, val ref: String)

data class ChatMessage(
    val id: String,
    val fromMe: Boolean,
    val text: String,
    val time: String,
    val attachments: List<Attachment> = emptyList(),
    /** 토론에서 누가 말했는지(일반 대화에서는 null) */
    val speaker: Speaker? = null,
    /** Duet에서 위젯 채널이 아닌 다른 채널의 메시지면 그 채널 id(저장하지 않음) */
    val channel: String? = null,
)

/** 토론 참가자: 사회는 Duet, 토론자는 Claude·ChatGPT 일반 대화 */
enum class Speaker(val label: String, val login: Agent) {
    HOST("Duet 사회", Agent.DUET),
    CLAUDE("Claude", Agent.DUET),
    GPT("ChatGPT", Agent.DOTS),
}

/** 내려받을 주소와 함께 보낼 헤더. */
data class DownloadTarget(val url: String, val name: String, val mime: String?, val headers: Map<String, String>)

/** 올릴 파일. */
class UploadFile(val name: String, val mime: String, val bytes: ByteArray)

class UnsupportedFeature(message: String) : Exception(message)

/** 서버에서 읽은 대화 상태. */
data class Snapshot(val messages: List<ChatMessage>, val working: Boolean, val openUrl: String)

interface AgentClient {
    /** 메시지(첨부 포함)를 보내고 서버가 붙인 메시지 ID를 돌려준다. */
    fun send(text: String, files: List<UploadFile> = emptyList()): String
    /** 첨부 파일을 내려받을 주소를 알아낸다. */
    fun download(attachment: Attachment): DownloadTarget
    /** 최근 대화를 오래된 것부터 순서대로 읽는다. */
    fun fetch(): Snapshot
}

class SignInRequired(agent: Agent) : Exception("${agent.label}에 다시 로그인해 주세요.")
