package com.dbsuperss.aichatwidget

import org.junit.Assert.assertEquals
import org.junit.Test

/** 서버가 최신 것부터 줘도, 같은 시각 조각이 있어도 대화는 오래된 것 → 새것 순서여야 한다 */
class OrderTest {
    private fun m(id: String, t: String) = ChatMessage(id, false, id, t)

    @Test
    fun newestFirstWithTies() {
        val api = listOf(
            m("답-2", "2026-12-17T03:00:05Z"),
            m("답-1", "2026-12-17T03:00:05Z"),
            m("질문", "2026-12-17T03:00:00.500Z"),
        )
        assertEquals(listOf("질문", "답-1", "답-2"), chronological(api).map { it.id })
    }

    @Test
    fun oldestFirstStays() {
        val api = listOf(m("a", "2026-12-17T03:00:00Z"), m("b", "2026-12-17T03:00:01.2Z"), m("c", "2026-12-17T03:00:01.2Z"))
        assertEquals(listOf("a", "b", "c"), chronological(api).map { it.id })
    }
}
