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
        val store = Store(applicationContext)
        val client = agent.client(Http(applicationContext), store)
        fun update(status: String) {
            store.setStatus(agent, status)
            ChatWidgetProvider.refreshAll(applicationContext)
        }
        try {
            if (text.isNullOrBlank() && fileUris.isEmpty()) {
                update("불러오는 중…")
                save(store, agent, client.fetch())
                update("")
                return@withContext Result.success()
            }
            update(if (fileUris.isEmpty()) "보내는 중…" else "파일을 올리는 중…")
            val files = fileUris.map { readFile(Uri.parse(it)) }
            val sentId = client.send(text.orEmpty(), files)
            update("생각하는 중…")
            val deadline = System.currentTimeMillis() + TIMEOUT_MS
            var last = ""
            var stableSince = System.currentTimeMillis()
            while (System.currentTimeMillis() < deadline) {
                delay(POLL_MS)
                val snap = client.fetch()
                save(store, agent, snap)
                val mine = snap.messages.indexOfFirst { it.id == sentId }
                val reply = if (mine < 0) "" else snap.messages.drop(mine + 1)
                    .filter { !it.fromMe }.joinToString("\n") { it.text }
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
            dropPending(store, agent)
            update(e.message ?: "지원하지 않는 기능이에요.")
            Result.failure()
        } catch (e: SignInRequired) {
            update(e.message ?: "로그인이 필요해요.")
            Result.failure()
        } catch (e: Exception) {
            update("오류: ${e.message ?: e.javaClass.simpleName}")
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

    /** 서버에 못 보낸 임시 메시지를 지운다. */
    private fun dropPending(store: Store, agent: Agent) {
        store.setMessages(agent, store.messages(agent).filterNot { it.id.startsWith("local-") })
    }

    private fun save(store: Store, agent: Agent, snap: Snapshot) {
        // 서버 기록 + 아직 서버에 안 보이는 로컬 임시 메시지
        val server = snap.messages
        val pending = store.messages(agent).filter {
            it.id.startsWith("local-") && server.none { s -> s.fromMe && s.text == it.text && s.attachments.size == it.attachments.size }
        }
        store.setMessages(agent, server + pending)
        store.setOpenUrl(agent, snap.openUrl)
    }

    companion object {
        private const val KEY_AGENT = "agent"
        private const val KEY_TEXT = "text"
        private const val KEY_FILES = "files"
        private const val POLL_MS = 2_000L
        private const val TIMEOUT_MS = 4 * 60_000L

        /** files: (이름, content:// 주소) */
        fun send(context: Context, agent: Agent, text: String, files: List<Pair<String, Uri>> = emptyList()) {
            val store = Store(context)
            store.setMessages(
                agent,
                store.messages(agent) + ChatMessage(
                    "local-${System.nanoTime()}", true, text, Instant.now().toString(),
                    files.map { Attachment(it.first, "local") },
                ),
            )
            store.setStatus(agent, "보내는 중…")
            ChatWidgetProvider.refreshAll(context)
            enqueue(context, agent, text, files.map { it.second.toString() }.toTypedArray())
        }

        fun refresh(context: Context, agent: Agent) = enqueue(context, agent, null, emptyArray())

        private fun enqueue(context: Context, agent: Agent, text: String?, files: Array<String>) {
            val req = OneTimeWorkRequestBuilder<ChatWorker>()
                .setInputData(workDataOf(KEY_AGENT to agent.name, KEY_TEXT to text, KEY_FILES to files))
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                .build()
            // 같은 에이전트로 보낸 메시지는 순서대로 처리
            WorkManager.getInstance(context).enqueueUniqueWork("chat-${agent.name}", ExistingWorkPolicy.APPEND_OR_REPLACE, req)
        }
    }
}
