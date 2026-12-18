package com.dbsuperss.aichatwidget

import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import java.time.Instant

/**
 * 메시지를 보내고 답장이 끝날 때까지 기다리며 위젯을 갱신한다.
 * 팝업을 닫아도 계속 돌기 때문에, 답은 위젯에 나타난다.
 */
class ChatWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val agent = Agent.valueOf(inputData.getString(KEY_AGENT)!!)
        val text = inputData.getString(KEY_TEXT)
        val fileUris = inputData.getStringArray(KEY_FILES)?.toList().orEmpty()
        val localId = inputData.getString(KEY_LOCAL)
        val quiet = inputData.getBoolean(KEY_QUIET, false)
        var sent = false
        val store = Store(applicationContext)
        val client = agent.client(Http(applicationContext), store)
        fun update(status: String) {
            store.setStatus(agent, status)
            ChatWidgetProvider.refreshAll(applicationContext)
        }
        try {
            if (text.isNullOrBlank() && fileUris.isEmpty()) {
                // 새로고침은 보내기와 따로 돌기 때문에, 답을 기다리는 중('생각하는 중…')이면 그 상태 문구를 덮지 않는다
                fun busy() = store.status(agent).let { it.endsWith("…") && it != LOADING }
                val loud = !quiet && !busy()
                if (loud) update(LOADING)
                saveSnapshot(store, agent, client.fetch())
                val st = store.status(agent)
                if (loud || st == LOADING || st.startsWith("오류") || st.contains("연결")) update("")
                else ChatWidgetProvider.refreshAll(applicationContext)
                return@withContext Result.success()
            }
            update(if (fileUris.isEmpty()) "보내는 중…" else "파일을 올리는 중…")
            val files = fileUris.map { readFile(Uri.parse(it)) }
            val sentId = client.send(text.orEmpty(), files)
            sent = true
            update("생각하는 중…")
            val deadline = System.currentTimeMillis() + TIMEOUT_MS
            var last = ""
            var stableSince = System.currentTimeMillis()
            while (System.currentTimeMillis() < deadline) {
                delay(POLL_MS)
                // 한 번의 네트워크 오류로 답장 기다리기를 멈추지 않는다
                val snap = try {
                    client.fetch()
                } catch (e: SignInRequired) {
                    throw e
                } catch (e: Exception) {
                    update("연결이 불안정해요. 다시 확인하는 중…")
                    continue
                }
                saveSnapshot(store, agent, snap)
                val mine = snap.messages.indexOfFirst { it.id == sentId }
                // 다른 Duet 채널에서 온 말은 이 질문의 답이 아니다
                val reply = if (mine < 0) "" else snap.messages.drop(mine + 1)
                    .filter { !it.fromMe && it.channel == null }.joinToString("\n") { it.text }
                if (reply != last || snap.working) {
                    last = reply
                    stableSince = System.currentTimeMillis()
                    ChatWidgetProvider.refreshAll(applicationContext)
                }
                val settle = if (agent == Agent.DUET) 3_000 else 8_000
                if (reply.isNotEmpty() && !snap.working && System.currentTimeMillis() - stableSince >= settle) {
                    update("")
                    return@withContext Result.success()
                }
            }
            update(if (last.isEmpty()) "아직 답이 없어요. ↻로 새로고침하세요." else "")
            Result.success()
        } catch (e: UnsupportedFeature) {
            dropPending(store, agent, localId)
            update(e.message ?: "지원하지 않는 기능이에요.")
            Result.failure()
        } catch (e: SignInRequired) {
            if (!sent) dropPending(store, agent, localId)
            update(e.message ?: "로그인이 필요해요.")
            Result.failure()
        } catch (e: Exception) {
            // 백그라운드 새로고침의 일시적 실패는 조용히 넘긴다
            if (quiet) return@withContext Result.success()
            if (!sent) dropPending(store, agent, localId)
            update(if (sent) "오류: ${e.message ?: e.javaClass.simpleName}" else "보내지 못했어요: ${e.message ?: e.javaClass.simpleName}")
            Result.failure()
        }
    }

    private fun readFile(uri: Uri): UploadFile {
        val resolver = applicationContext.contentResolver
        var name = "file"
        resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
            if (c.moveToFirst()) c.getString(0)?.let { name = it }
        }
        val mime = resolver.getType(uri) ?: "application/octet-stream"
        val bytes = resolver.openInputStream(uri)?.use { input ->
            val out = java.io.ByteArrayOutputStream()
            val buf = ByteArray(64 * 1024)
            while (true) {
                val n = input.read(buf)
                if (n < 0) break
                out.write(buf, 0, n)
                if (out.size() > DotsClient.MAX_FILE) throw IllegalStateException("$name: 20MB까지만 보낼 수 있어요.")
            }
            out.toByteArray()
        } ?: throw IllegalStateException("$name 파일을 읽을 수 없어요.")
        return UploadFile(name, mime, bytes)
    }

    /** 서버에 못 보낸 임시 메시지를 지운다(id를 알면 그것만). */
    private fun dropPending(store: Store, agent: Agent, id: String?) {
        store.setMessages(agent, store.messages(agent).filterNot { if (id != null) it.id == id else it.id.startsWith("local-") })
    }

    companion object {
        private const val KEY_AGENT = "agent"
        private const val KEY_TEXT = "text"
        private const val KEY_FILES = "files"
        private const val KEY_LOCAL = "local"
        private const val KEY_QUIET = "quiet"
        private const val POLL_MS = 2_000L
        private const val TIMEOUT_MS = 4 * 60_000L

        /** files: (이름, content:// 주소) */
        fun send(context: Context, agent: Agent, text: String, files: List<Pair<String, Uri>> = emptyList()) {
            val store = Store(context)
            val localId = "local-${System.nanoTime()}"
            store.setMessages(
                agent,
                store.messages(agent) + ChatMessage(
                    localId, true, text, Instant.now().toString(),
                    files.map { Attachment(it.first, "local") },
                ),
            )
            store.setStatus(agent, "보내는 중…")
            ChatWidgetProvider.refreshAll(context)
            enqueue(context, agent, text, files.map { it.second.toString() }.toTypedArray(), localId)
        }

        fun saveSnapshot(store: Store, agent: Agent, snap: Snapshot) {
            // 서버 기록 + 아직 서버에 안 보이는 로컬 임시 메시지
            val server = snap.messages
            val pending = store.messages(agent).filter {
                it.id.startsWith("local-") && server.none { s -> s.fromMe && s.text == it.text && s.attachments.size == it.attachments.size }
            }
            store.setMessages(agent, server + pending)
            store.setOpenUrl(agent, snap.openUrl)
        }

        private const val LOADING = "불러오는 중…"

        /**
         * 새로고침. 보내기 작업 줄(chat-…)에 넣으면 답을 기다리는 작업이 끝날 때까지 몇 분씩 밀리므로 따로 돌린다.
         * 이미 새로고침 중이면 한 번만 돈다.
         */
        fun refresh(context: Context, agent: Agent) {
            val req = OneTimeWorkRequestBuilder<ChatWorker>()
                .setInputData(workDataOf(KEY_AGENT to agent.name))
                .setConstraints(online)
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork("refresh-${agent.name}", ExistingWorkPolicy.KEEP, req)
        }

        private fun quietRequest(agent: Agent) = workDataOf(KEY_AGENT to agent.name, KEY_QUIET to true)
        private val online = Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()

        /** 15분마다(안드로이드 최소 주기) 두 에이전트를 조용히 새로고침. 여러 번 불러도 하나만 유지된다. */
        fun schedulePeriodic(context: Context) {
            Agent.values().forEach { agent ->
                val req = androidx.work.PeriodicWorkRequestBuilder<ChatWorker>(15, java.util.concurrent.TimeUnit.MINUTES)
                    .setInputData(quietRequest(agent))
                    .setConstraints(online)
                    .build()
                WorkManager.getInstance(context)
                    .enqueueUniquePeriodicWork("sync-${agent.name}", androidx.work.ExistingPeriodicWorkPolicy.KEEP, req)
            }
        }

        fun cancelPeriodic(context: Context) {
            Agent.values().forEach { WorkManager.getInstance(context).cancelUniqueWork("sync-${it.name}") }
        }

        private fun enqueue(context: Context, agent: Agent, text: String?, files: Array<String>, localId: String?) {
            val req = OneTimeWorkRequestBuilder<ChatWorker>()
                .setInputData(workDataOf(KEY_AGENT to agent.name, KEY_TEXT to text, KEY_FILES to files, KEY_LOCAL to localId))
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                .build()
            // 같은 에이전트로 보낸 메시지는 순서대로 처리
            WorkManager.getInstance(context).enqueueUniqueWork("chat-${agent.name}", ExistingWorkPolicy.APPEND_OR_REPLACE, req)
        }
    }
}
