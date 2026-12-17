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

    @Test
    fun readsOtherTimeFormats() {
        val base = timeOrNull("2026-12-17T03:00:01Z")!!
        assertEquals(base, timeOrNull("2026-12-17 03:00:01+00"))
        assertEquals(base, timeOrNull("2026-12-17 03:00:01.000000+00:00"))
        assertEquals(base, timeOrNull("2026-12-17T12:00:01+09:00"))
        assertEquals(base, timeOrNull(base.toEpochMilli().toString()))
        assertEquals(base, timeOrNull(base.epochSecond.toString()))
    }

    /** 시각을 못 읽는 형식이어도 서버가 최신 것부터 주면 뒤집어서 오래된 것부터 */
    @Test
    fun unreadableTimesFallBackToTextOrder() {
        val api = listOf(m("c", "2026/12/17 03:00:02"), m("b", "2026/12/17 03:00:01"), m("a", "2026/12/17 03:00:00"))
        assertEquals(listOf("a", "b", "c"), chronological(api).map { it.id })
    }

    /** Duet처럼 공백·짧은 시간대 형식으로 최신 것부터 와도 순서가 맞아야 한다 */
    @Test
    fun duetStyleNewestFirst() {
        val api = listOf(
            m("답", "2026-12-17 03:00:05.200000+00"),
            m("질문", "2026-12-17 03:00:01.100000+00"),
            m("예전 답", "2026-12-17 02:59:00+00"),
        )
        assertEquals(listOf("예전 답", "질문", "답"), chronological(api).map { it.id })
    }
}
