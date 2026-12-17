package com.dbsuperss.aichatwidget

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class DebateTest {
    @Test
    fun claudeStreamBothFormats() {
        val stream = """
            event: message_start
            data: {"type":"message_start","message":{"uuid":"m1"}}

            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"안녕"}}
            data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"하세요"}}
            data: {"type":"completion","completion":"!"}
            data: {"type":"message_stop"}
        """.trimIndent()
        assertEquals("안녕하세요!", ClaudeChat.parseStream(stream))
    }

    private val history = listOf(
        ChatMessage("debate-topic-1", true, "주제: X", ""),
        ChatMessage("a", false, "클로드 의견", "", speaker = Speaker.CLAUDE),
        ChatMessage("b", false, "지피티 의견", "", speaker = Speaker.GPT),
        ChatMessage("c", false, "정리합니다.\n질문: 비용은 어떤가요?", "", speaker = Speaker.HOST),
    )

    @Test
    fun debaterSeesHostQuestionAndOthers() {
        val p = DebateWorker.debaterPrompt("X", Speaker.CLAUDE, history, "짧게", 2, final = false)
        assertTrue(p.startsWith("[토론] 주제: X"))
        assertTrue(p.contains("사회자의 질문: 비용은 어떤가요?"))
        assertTrue(p.contains("- ChatGPT: 지피티 의견"))
        assertTrue(p.contains("청중(사용자)이 덧붙인 말: 짧게"))
        assertTrue(p.contains("ChatGPT의 마지막 발언에 반박"))
    }

    @Test
    fun firstSpeakerStatesPosition() {
        val p = DebateWorker.debaterPrompt("X", Speaker.CLAUDE, history.take(1), null, 1, final = false)
        assertTrue(p.contains("입장을 5문장 이내로"))
        assertFalse(p.contains("사회자의 질문"))
    }

    @Test
    fun hostSummarizesOnlyThisRound() {
        val more = history + listOf(
            ChatMessage("d", false, "클로드 2라운드", "", speaker = Speaker.CLAUDE),
            ChatMessage("e", false, "지피티 2라운드", "", speaker = Speaker.GPT),
        )
        val p = DebateWorker.hostPrompt("X", more, final = false)
        assertTrue(p.contains("클로드 2라운드") && p.contains("지피티 2라운드"))
        assertFalse(p.contains("클로드 의견"))
        assertTrue(p.contains("질문: "))
    }
}
