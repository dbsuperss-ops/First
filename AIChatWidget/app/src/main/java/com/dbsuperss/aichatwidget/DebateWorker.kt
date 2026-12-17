package com.dbsuperss.aichatwidget

import android.content.Context
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import java.time.Instant

/**
 * 주제를 받아 Duet와 Dots가 번갈아 말하게 한다.
 * 한 번 실행에 한 사람의 한 차례만 처리하고 다음 차례를 이어 붙인다
 * (WorkManager 한 번 실행은 10분을 넘길 수 없어서).
 */
class DebateWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val turn = inputData.getInt(KEY_TURN, 0)
        val store = Store(applicationContext)
        if (!store.debateRunning) return@withContext Result.success()
        val topic = store.prefs.getString(KEY_TOPIC, "").orEmpty()
        val total = store.debateRounds.coerceIn(1, DEBATE_ENDLESS) * 2
        val speaker = if (turn % 2 == 0) Agent.DUET else Agent.DOTS
        val client = speaker.client(Http(applicationContext), store)
        fun update(status: String) {
            store.setDebateStatus(status)
            ChatWidgetProvider.refreshAll(applicationContext)
        }
        fun stop(status: String): Result {
            store.debateRunning = false
            update(status)
            return Result.failure()
        }
        try {
            update("${short(speaker)} 차례 (${turn + 1}/$total)")
            val last = store.debateMessages().lastOrNull { it.speaker != null && it.speaker != speaker }?.text
            val sentId = client.send(prompt(topic, speaker, last, turn, total), emptyList())
            val deadline = System.currentTimeMillis() + TIMEOUT_MS
            var reply = ""
            var replyId = ""
            var stableSince = System.currentTimeMillis()
            while (System.currentTimeMillis() < deadline) {
                delay(POLL_MS)
                if (!store.debateRunning) return@withContext Result.success()
                val snap = try {
                    client.fetch()
                } catch (e: SignInRequired) {
                    throw e
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    continue
                }
                ChatWorker.saveSnapshot(store, speaker, snap)
                val mine = snap.messages.indexOfFirst { it.id == sentId }
                val answers = if (mine < 0) emptyList() else snap.messages.drop(mine + 1).filter { !it.fromMe }
                val text = answers.joinToString("\n") { it.text }.trim()
                if (text != reply || snap.working) {
                    reply = text
                    replyId = answers.lastOrNull()?.id.orEmpty()
                    stableSince = System.currentTimeMillis()
                }
                val settle = if (speaker == Agent.DUET) 3_000 else 8_000
                if (reply.isNotEmpty() && !snap.working && System.currentTimeMillis() - stableSince >= settle) break
            }
            if (reply.isEmpty()) return@withContext stop("${short(speaker)}의 답이 없어 토론을 멈췄어요.")
            if (!store.debateRunning) return@withContext Result.success()
            store.setDebateMessages(
                store.debateMessages() + ChatMessage("debate-$turn-$replyId", false, reply, Instant.now().toString(), speaker = speaker),
            )
            if (turn + 1 >= total) {
                store.debateRunning = false
                update("토론이 끝났어요.")
            } else {
                enqueue(applicationContext, turn + 1)
                update("${short(speaker.other())} 차례 (${turn + 2}/$total)")
            }
            Result.success()
        } catch (e: CancellationException) {
            throw e
        } catch (e: SignInRequired) {
            stop("${short(speaker)}: ${e.message ?: "로그인이 필요해요."}")
        } catch (e: UnsupportedFeature) {
            stop(e.message ?: "지원하지 않는 기능이에요.")
        } catch (e: Exception) {
            stop("오류로 토론을 멈췄어요: ${e.message ?: e.javaClass.simpleName}")
        }
    }

    companion object {
        private const val KEY_TURN = "turn"
        private const val KEY_TOPIC = "debate_topic"
        private const val WORK = "debate"
        private const val POLL_MS = 2_000L
        private const val TIMEOUT_MS = 4 * 60_000L

        fun short(agent: Agent) = agent.label.substringAfter(' ')

        /** 각 에이전트에게 보내는 말. 모두 [토론]으로 시작해 평소 대화와 구분된다. */
        fun prompt(topic: String, speaker: Agent, opponent: String?, turn: Int, total: Int): String {
            val other = speaker.other().label
            val lastTurn = turn >= total - 2
            val ask = if (lastTurn) "이번이 당신의 마지막 발언입니다. 토론을 마무리하며 결론을 3문장 이내로 정리해 주세요."
            else "5문장 이내로 짧게 말해 주세요."
            val rules = "다른 작업이나 도구 사용 없이 토론 발언만 한국어로 해 주세요."
            return buildString {
                append("[토론] 주제: ").append(topic).append('\n')
                if (turn < 2) append("당신은 ${speaker.label}로서 ${other}와 이 주제로 토론합니다. $rules\n")
                if (opponent == null) append("먼저 당신의 입장을 밝혀 주세요. ")
                else append("${other}의 발언:\n\"").append(opponent.take(1500)).append("\"\n이에 반박하거나 보완해 주세요. ")
                append(ask)
            }
        }

        fun start(context: Context, topic: String) {
            val store = Store(context)
            store.prefs.edit().putString(KEY_TOPIC, topic).apply()
            store.setDebateMessages(listOf(ChatMessage("debate-topic-${System.nanoTime()}", true, "주제: $topic", Instant.now().toString())))
            store.debateRunning = true
            store.setDebateStatus("${short(Agent.DUET)} 차례 (1/${store.debateRounds.coerceIn(1, DEBATE_ENDLESS) * 2})")
            ChatWidgetProvider.refreshAll(context)
            enqueue(context, 0, ExistingWorkPolicy.REPLACE)
        }

        fun stop(context: Context) {
            val store = Store(context)
            store.debateRunning = false
            WorkManager.getInstance(context).cancelUniqueWork(WORK)
            store.setDebateStatus("토론을 멈췄어요.")
            ChatWidgetProvider.refreshAll(context)
        }

        private fun enqueue(context: Context, turn: Int, policy: ExistingWorkPolicy = ExistingWorkPolicy.APPEND_OR_REPLACE) {
            val req = OneTimeWorkRequestBuilder<DebateWorker>()
                .setInputData(workDataOf(KEY_TURN to turn))
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(WORK, policy, req)
        }
    }
}
