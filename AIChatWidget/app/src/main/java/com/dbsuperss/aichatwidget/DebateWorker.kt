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
 * 토론: 주제를 받아 Claude와 ChatGPT(둘 다 에이전트가 아닌 일반 대화)가 차례로 말하고,
 * Duet이 사회자로 그 라운드의 쟁점을 정리하며 다음 질문을 던진다.
 * 한 라운드(Claude → ChatGPT → Duet 사회)가 끝나면 멈추고 '다음 라운드'나 '마무리'를 기다린다.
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
        // 이 차례가 이미 끝났으면(겹쳐 돈 작업이 먼저 저장하고 다음 차례를 이었으면) 할 일이 없다
        if (store.debateMessages().any { it.id.startsWith("debate-$gen-$turn-") }) return@withContext Result.success()
        val speaker = ORDER[turn]
        val round = store.debateRound
        fun update(status: String) {
            if (!alive()) return
            store.setDebateStatus(status)
            ChatWidgetProvider.refreshAll(applicationContext)
        }
        fun stop(status: String, login: Agent? = null): Result {
            // 시스템이 멈춘 작업은 다시 실행되므로 여기서 토론을 끝내지 않는다
            if (!alive() || isStopped) return Result.success()
            store.prefs.edit().putString(KEY_LOGIN, login?.name).remove(KEY_SENT).apply()
            store.setDebateStatus(status)
            store.debateRunning = false
            ChatWidgetProvider.refreshAll(applicationContext)
            return Result.failure()
        }
        try {
            update(working(round, speaker))
            val topic = store.prefs.getString(KEY_TOPIC, "").orEmpty()
            val note = store.prefs.getString(KEY_NOTE, null)
            val final = store.debateFinal
            val history = store.debateMessages()
            val (reply, replyId) = when (speaker) {
                Speaker.CLAUDE -> ClaudeChat(Http(applicationContext), store)
                    .ask(debaterPrompt(topic, speaker, history, note, round, final), topic) { alive() && !isStopped } to ""
                Speaker.GPT -> GptChat.ask(applicationContext, debaterPrompt(topic, speaker, history, note, round, final)) { stage ->
                    update("${round}라운드: ChatGPT $stage…")
                } to ""
                Speaker.HOST -> host(store, gen, turn, hostPrompt(topic, history, final))
                    ?: return@withContext stop("Duet 사회의 답이 없거나 너무 오래 걸려 이번 라운드를 멈췄어요.")
            }
            // 시스템이 이 작업을 멈추고 다시 실행했다면(네트워크가 잠깐 끊긴 경우 등) 다시 실행된 쪽만 이어 간다
            if (!alive() || isStopped) return@withContext Result.success()
            val saved = synchronized(SAVE_LOCK) {
                // 같은 차례의 발언이 이미 저장됐으면(겹쳐 돈 작업) 두 번 남기거나 다음 차례를 두 번 잇지 않는다
                if (store.debateMessages().any { it.id.startsWith("debate-$gen-$turn-") }) false
                else {
                    store.prefs.edit().remove(KEY_SENT).commit()
                    store.setDebateMessages(
                        store.debateMessages() + ChatMessage("debate-$gen-$turn-$replyId", false, reply, Instant.now().toString(), speaker = speaker),
                    )
                    true
                }
            }
            if (!saved) return@withContext Result.success()
            if (turn + 1 < ORDER.size) {
                enqueue(applicationContext, turn + 1, gen, ExistingWorkPolicy.APPEND_OR_REPLACE)
                update(working(round, ORDER[turn + 1]))
            } else if (final) {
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
            stop("${speaker.label}: ${e.message ?: "로그인이 필요해요."}", login = speaker.login)
        } catch (e: UnsupportedFeature) {
            stop(e.message ?: "지원하지 않는 기능이에요.")
        } catch (e: Exception) {
            stop("오류로 이번 라운드를 멈췄어요: ${e.message ?: e.javaClass.simpleName}")
        }
    }

    /**
     * Duet 사회에게 정리를 부탁하고 답을 기다린다. 이미 보낸 부탁(네트워크가 끊겨 다시 실행된 경우)은 다시 보내지 않는다.
     * 답이 없거나 시간 안에 끝나지 않으면 null.
     */
    private suspend fun host(store: Store, gen: Long, turn: Int, prompt: String): Pair<String, String>? {
        fun alive() = store.debateRunning && store.debateGen == gen
        val client = Agent.DUET.client(Http(applicationContext), store)
        val tag = "$gen:$turn:"
        val saved = store.prefs.getString(KEY_SENT, null)
        val sentId = if (saved != null && saved.startsWith(tag)) {
            saved.removePrefix(tag)
        } else {
            if (!alive()) return null
            client.send(prompt, emptyList()).also { store.prefs.edit().putString(KEY_SENT, tag + it).commit() }
        }
        val deadline = System.currentTimeMillis() + TIMEOUT_MS
        var reply = ""
        var replyId = ""
        var stableSince = System.currentTimeMillis()
        while (System.currentTimeMillis() < deadline) {
            delay(POLL_MS)
            if (!alive()) return null
            val snap = try {
                client.fetch()
            } catch (e: SignInRequired) {
                throw e
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                continue
            }
            ChatWorker.saveSnapshot(store, Agent.DUET, snap)
            // 위젯 채널의 대화만 본다(다른 Duet 채널에서 온 말은 사회자의 답이 아니다)
            val own = snap.messages.filter { it.channel == null }
            val mine = own.indexOfFirst { it.id == sentId }
            // 부탁 바로 뒤에 이어진 답만 본다(그 뒤에 따로 보낸 대화는 섞지 않는다)
            val answers = if (mine < 0) emptyList() else own.drop(mine + 1).takeWhile { !it.fromMe }
            val text = answers.joinToString("\n") { it.text }.trim()
            if (text != reply || snap.working) {
                reply = text
                replyId = answers.lastOrNull()?.id.orEmpty()
                stableSince = System.currentTimeMillis()
            }
            // 쓰다 만 답은 받지 않는다: 작업이 끝나고 잠시 그대로일 때만
            if (reply.isNotEmpty() && !snap.working && System.currentTimeMillis() - stableSince >= 3_000) return reply to replyId
        }
        return null
    }

    companion object {
        /** 한 라운드의 발언 순서: Claude → ChatGPT → Duet 사회 정리 */
        private val ORDER = listOf(Speaker.CLAUDE, Speaker.GPT, Speaker.HOST)
        private val SAVE_LOCK = Any()
        private const val KEY_TURN = "turn"
        private const val KEY_GEN = "gen"
        private const val KEY_TOPIC = "debate_topic"
        private const val KEY_NOTE = "debate_note"
        private const val KEY_SENT = "debate_sent"
        private const val KEY_LOGIN = "debate_login"
        private const val WORK = "debate"
        private const val POLL_MS = 2_000L
        private const val TIMEOUT_MS = 5 * 60_000L

        private fun working(round: Int, who: Speaker) =
            if (who == Speaker.HOST) "${round}라운드: Duet이 정리하는 중…" else "${round}라운드: ${who.label} 차례…"

        /** 로그인 문제로 멈췄을 때 어느 쪽에 다시 로그인해야 하는지 */
        fun loginNeeded(context: Context): Agent? =
            Store(context).prefs.getString(KEY_LOGIN, null)?.let { runCatching { Agent.valueOf(it) }.getOrNull() }

        /** 사회자의 마지막 질문('질문:'으로 시작하는 줄, 없으면 마지막 정리 전체) */
        private fun hostQuestion(history: List<ChatMessage>): String? {
            val last = history.lastOrNull { it.speaker == Speaker.HOST }?.text ?: return null
            return last.lines().lastOrNull { it.trim().startsWith("질문") }?.substringAfter(':')?.trim()?.takeIf { it.isNotEmpty() }
                ?: last.take(600)
        }

        /** 토론자(Claude·ChatGPT 일반 대화)에게 보내는 말. 토론자는 이전 대화를 기억하지 못해도 되게 필요한 맥락을 모두 넣는다. */
        fun debaterPrompt(topic: String, who: Speaker, history: List<ChatMessage>, note: String?, round: Int, final: Boolean): String {
            val other = if (who == Speaker.CLAUDE) Speaker.GPT else Speaker.CLAUDE
            val recent = history.filter { it.speaker == Speaker.CLAUDE || it.speaker == Speaker.GPT }.takeLast(4)
            return buildString {
                append("[토론] 주제: ").append(topic).append("\n")
                append("당신은 ${who.label}로서 ${other.label}와 이 주제로 토론하고 있습니다. 사회자는 Claude Duet입니다. ")
                append("도구나 검색 없이 토론 발언만 한국어로 해 주세요.\n")
                hostQuestion(history)?.let { append("사회자의 질문: ").append(it).append("\n") }
                if (!note.isNullOrBlank()) append("청중(사용자)이 덧붙인 말: ").append(note).append("\n")
                if (recent.isNotEmpty()) {
                    append("지금까지의 발언:\n")
                    recent.forEach { append("- ${it.speaker!!.label}: ").append(it.text.take(700)).append("\n") }
                }
                append(
                    when {
                        final -> "이번이 마지막 발언입니다. 당신의 결론을 3문장 이내로 정리해 주세요."
                        recent.none { it.speaker == other } -> "당신의 입장을 5문장 이내로 밝혀 주세요."
                        else -> "${other.label}의 마지막 발언에 반박하거나 보완해 5문장 이내로 말해 주세요."
                    },
                )
            }
        }

        /** Duet 사회에게 보내는 말: 이번 라운드 발언을 정리하고 다음 질문을 던지게 한다. */
        fun hostPrompt(topic: String, history: List<ChatMessage>, final: Boolean): String {
            val start = history.indexOfLast { it.speaker == Speaker.HOST } + 1
            val round = history.drop(start).filter { it.speaker == Speaker.CLAUDE || it.speaker == Speaker.GPT }
            return buildString {
                append("[토론 사회] 주제: ").append(topic).append("\n")
                append("당신은 Claude와 ChatGPT의 토론을 진행하는 사회자입니다. 다른 작업은 하지 말고 사회자 발언만 한국어로 해 주세요.\n")
                append("이번 라운드 발언:\n")
                round.forEach { append("- ${it.speaker!!.label}: ").append(it.text.take(1200)).append("\n") }
                append(
                    if (final) "토론을 마칩니다. 두 토론자의 결론을 공정하게 종합해 최종 정리를 5문장 이내로 해 주세요."
                    else "쟁점을 3문장 이내로 정리하고, 다음 라운드에서 두 토론자에게 던질 질문 하나를 마지막 줄에 '질문: '으로 시작해 써 주세요.",
                )
            }
        }

        /** 새 주제로 토론을 시작하고 1라운드를 진행한다. */
        fun start(context: Context, topic: String) {
            val store = Store(context)
            store.prefs.edit().putString(KEY_TOPIC, topic).remove(KEY_NOTE).remove(KEY_SENT).remove(KEY_LOGIN).apply()
            ClaudeChat.reset(store)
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
            store.setDebateStatus(working(store.debateRound, ORDER.first()))
            ChatWidgetProvider.refreshAll(context)
            enqueue(context, 0, gen, ExistingWorkPolicy.REPLACE)
        }

        /** 지금 토론을 닫는다(진행 중이면 멈춘다). 다음 입력은 새 주제로 시작한다. */
        fun close(context: Context) {
            val store = Store(context)
            if (store.debateRunning) stop(context)
            store.debateOpen = false
            store.setDebateStatus("새 주제를 입력하면 새 토론을 시작해요.")
            ChatWidgetProvider.refreshAll(context)
        }

        /** 진행 중인 라운드를 멈춘다. 토론은 열린 채로 남아 다음 라운드를 다시 할 수 있다. */
        fun stop(context: Context) {
            val store = Store(context)
            store.debateGen = store.debateGen + 1 // 늦게 끝나는 작업이 상태를 덮어쓰지 못하게
            store.debateRunning = false
            store.prefs.edit().remove(KEY_SENT).apply()
            // 멈춘 Claude 요청이 아직 돌고 있을 수 있어서, 다음 라운드는 새 대화방에서(겹치는 요청 방지).
            // 토론자에게는 매번 필요한 맥락을 다 보내므로 대화방이 바뀌어도 이어진다.
            ClaudeChat.reset(store)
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
