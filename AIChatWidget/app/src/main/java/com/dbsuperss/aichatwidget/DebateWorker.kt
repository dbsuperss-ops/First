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
 * 주제를 받아 Duet와 Dots가 라운드마다 한 번씩 말하게 한다.
 * 한 라운드(Duet → Dots)가 끝나면 멈추고, 사용자가 '다음 라운드'나 '마무리'를 누를 때까지 기다린다.
 * 한 번 실행에 한 사람의 발언만 처리하고 같은 라운드의 다음 발언을 이어 붙인다
 * (WorkManager 한 번 실행은 10분을 넘길 수 없어서).
 */
class DebateWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val turn = inputData.getInt(KEY_TURN, 0)
        val gen = inputData.getLong(KEY_GEN, -1)
        val store = Store(applicationContext)
        // 멈췄거나 새 토론·새 라운드가 시작됐으면 이 작업은 더 아무것도 쓰지 않는다
        fun alive() = store.debateRunning && store.debateGen == gen
        if (!alive()) return@withContext Result.success()
        val speaker = if (turn == 0) Agent.DUET else Agent.DOTS
        val round = store.debateRound
        val client = speaker.client(Http(applicationContext), store)
        fun update(status: String) {
            if (!alive()) return
            store.setDebateStatus(status)
            ChatWidgetProvider.refreshAll(applicationContext)
        }
        fun stop(status: String, login: Agent? = null): Result {
            if (!alive()) return Result.success()
            store.prefs.edit().putString(KEY_LOGIN, login?.name).remove(KEY_SENT).apply()
            store.setDebateStatus(status)
            store.debateRunning = false
            ChatWidgetProvider.refreshAll(applicationContext)
            return Result.failure()
        }
        try {
            update("${round}라운드: ${short(speaker)} 차례…")
            // 이 발언의 질문을 이미 보냈다면(네트워크가 끊겨 다시 실행된 경우) 다시 보내지 않고 답만 기다린다
            val tag = "$gen:$turn:"
            val saved = store.prefs.getString(KEY_SENT, null)
            val sentId = if (saved != null && saved.startsWith(tag)) {
                saved.removePrefix(tag)
            } else {
                val last = store.debateMessages().lastOrNull { it.speaker != null && it.speaker != speaker }?.text
                val note = store.prefs.getString(KEY_NOTE, null)
                val text = prompt(store.prefs.getString(KEY_TOPIC, "").orEmpty(), speaker, last, note, round, store.debateFinal)
                if (!alive()) return@withContext Result.success()
                client.send(text, emptyList()).also { store.prefs.edit().putString(KEY_SENT, tag + it).commit() }
            }

            val deadline = System.currentTimeMillis() + TIMEOUT_MS
            var reply = ""
            var replyId = ""
            var settled = false
            var stableSince = System.currentTimeMillis()
            while (System.currentTimeMillis() < deadline) {
                delay(POLL_MS)
                if (!alive()) return@withContext Result.success()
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
                // 토론 질문 바로 뒤에 이어진 답만 본다(그 뒤에 사용자가 따로 보낸 대화는 섞지 않는다)
                val answers = if (mine < 0) emptyList() else snap.messages.drop(mine + 1).takeWhile { !it.fromMe }
                val text = answers.joinToString("\n") { it.text }.trim()
                if (text != reply || snap.working) {
                    reply = text
                    replyId = answers.lastOrNull()?.id.orEmpty()
                    stableSince = System.currentTimeMillis()
                }
                val settle = if (speaker == Agent.DUET) 3_000 else 8_000
                if (reply.isNotEmpty() && !snap.working && System.currentTimeMillis() - stableSince >= settle) {
                    settled = true
                    break
                }
            }
            // 쓰다 만 답을 발언으로 남기지 않는다
            if (!settled) {
                return@withContext stop(
                    if (reply.isEmpty()) "${short(speaker)}의 답이 없어 이번 라운드를 멈췄어요."
                    else "${short(speaker)}의 답이 너무 오래 걸려 이번 라운드를 멈췄어요.",
                )
            }
            if (!alive()) return@withContext Result.success()
            store.prefs.edit().remove(KEY_SENT).commit()
            store.setDebateMessages(
                store.debateMessages() + ChatMessage("debate-$gen-$turn-$replyId", false, reply, Instant.now().toString(), speaker = speaker),
            )
            if (turn == 0) {
                enqueue(applicationContext, 1, gen, ExistingWorkPolicy.APPEND_OR_REPLACE)
                update("${round}라운드: ${short(Agent.DOTS)} 차례…")
            } else if (store.debateFinal) {
                store.setDebateStatus("토론이 끝났어요. 새 주제를 입력하면 다시 시작해요.")
                store.debateOpen = false
                store.debateRunning = false
                ChatWidgetProvider.refreshAll(applicationContext)
            } else {
                store.setDebateStatus("${round}라운드가 끝났어요.")
                store.debateRunning = false
                ChatWidgetProvider.refreshAll(applicationContext)
            }
            Result.success()
        } catch (e: CancellationException) {
            throw e
        } catch (e: SignInRequired) {
            stop("${short(speaker)}: ${e.message ?: "로그인이 필요해요."}", login = speaker)
        } catch (e: UnsupportedFeature) {
            stop(e.message ?: "지원하지 않는 기능이에요.")
        } catch (e: Exception) {
            stop("오류로 이번 라운드를 멈췄어요: ${e.message ?: e.javaClass.simpleName}")
        }
    }

    companion object {
        private const val KEY_TURN = "turn"
        private const val KEY_GEN = "gen"
        private const val KEY_TOPIC = "debate_topic"
        private const val KEY_NOTE = "debate_note"
        private const val KEY_SENT = "debate_sent"
        private const val KEY_LOGIN = "debate_login"
        private const val WORK = "debate"
        private const val POLL_MS = 2_000L
        private const val TIMEOUT_MS = 5 * 60_000L

        fun short(agent: Agent) = agent.label.substringAfter(' ')

        /** 로그인 문제로 멈췄을 때 어느 쪽에 다시 로그인해야 하는지 */
        fun loginNeeded(context: Context): Agent? =
            Store(context).prefs.getString(KEY_LOGIN, null)?.let { runCatching { Agent.valueOf(it) }.getOrNull() }

        /** 각 에이전트에게 보내는 말. 모두 [토론]으로 시작해 평소 대화와 구분된다. */
        fun prompt(topic: String, speaker: Agent, opponent: String?, note: String?, round: Int, final: Boolean): String {
            val other = speaker.other().label
            val rules = "다른 작업이나 도구 사용 없이 토론 발언만 한국어로 해 주세요."
            return buildString {
                append("[토론] 주제: ").append(topic).append('\n')
                if (round == 1) append("당신은 ${speaker.label}로서 ${other}와 이 주제로 토론합니다. $rules\n")
                if (!note.isNullOrBlank()) append("사회자가 이번 라운드에 덧붙인 말: ").append(note).append('\n')
                if (opponent == null) append("먼저 당신의 입장을 밝혀 주세요. ")
                else append("${other}의 발언:\n\"").append(opponent.take(1500)).append("\"\n이에 반박하거나 보완해 주세요. ")
                append(
                    if (final) "이번이 마지막 발언입니다. 토론을 마무리하며 결론을 3문장 이내로 정리해 주세요."
                    else "5문장 이내로 짧게 말해 주세요.",
                )
            }
        }

        /** 새 주제로 토론을 시작하고 1라운드를 진행한다. */
        fun start(context: Context, topic: String) {
            val store = Store(context)
            store.prefs.edit().putString(KEY_TOPIC, topic).remove(KEY_NOTE).remove(KEY_SENT).remove(KEY_LOGIN).apply()
            store.setDebateMessages(listOf(ChatMessage("debate-topic-${System.nanoTime()}", true, "주제: $topic", Instant.now().toString())))
            store.debateOpen = true
            store.debateRound = 0
            beginRound(context, store, note = null, final = false)
        }

        /** 다음 라운드(또는 결론을 말하는 마무리 라운드). note는 사용자가 덧붙인 말. */
        fun next(context: Context, note: String?, final: Boolean) {
            val store = Store(context)
            if (!store.debateOpen || store.debateRunning) return
            if (!note.isNullOrBlank()) {
                store.setDebateMessages(store.debateMessages() + ChatMessage("debate-note-${System.nanoTime()}", true, note, Instant.now().toString()))
            }
            beginRound(context, store, note, final)
        }

        private fun beginRound(context: Context, store: Store, note: String?, final: Boolean) {
            val gen = store.debateGen + 1
            store.debateGen = gen
            store.prefs.edit().putString(KEY_NOTE, note).remove(KEY_SENT).remove(KEY_LOGIN).apply()
            store.debateRound = store.debateRound + 1
            store.debateFinal = final
            store.debateRunning = true
            store.setDebateStatus("${store.debateRound}라운드: ${short(Agent.DUET)} 차례…")
            ChatWidgetProvider.refreshAll(context)
            enqueue(context, 0, gen, ExistingWorkPolicy.REPLACE)
        }

        /** 진행 중인 라운드를 멈춘다. 토론은 열린 채로 남아 다음 라운드를 다시 할 수 있다. */
        fun stop(context: Context) {
            val store = Store(context)
            store.debateGen = store.debateGen + 1 // 늦게 끝나는 작업이 상태를 덮어쓰지 못하게
            store.debateRunning = false
            store.prefs.edit().remove(KEY_SENT).apply()
            WorkManager.getInstance(context).cancelUniqueWork(WORK)
            store.setDebateStatus("이번 라운드를 멈췄어요.")
            ChatWidgetProvider.refreshAll(context)
        }

        private fun enqueue(context: Context, turn: Int, gen: Long, policy: ExistingWorkPolicy) {
            val req = OneTimeWorkRequestBuilder<DebateWorker>()
                .setInputData(workDataOf(KEY_TURN to turn, KEY_GEN to gen))
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(WORK, policy, req)
        }
    }
}
