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

data class ChatMessage(val id: String, val fromMe: Boolean, val text: String, val time: String)

/** 서버에서 읽은 대화 상태. */
data class Snapshot(val messages: List<ChatMessage>, val working: Boolean, val openUrl: String)

interface AgentClient {
    /** 메시지를 보내고 서버가 붙인 메시지 ID를 돌려준다. */
    fun send(text: String): String
    /** 최근 대화를 오래된 것부터 순서대로 읽는다. */
    fun fetch(): Snapshot
}

class SignInRequired(agent: Agent) : Exception("${agent.label}에 다시 로그인해 주세요.")
