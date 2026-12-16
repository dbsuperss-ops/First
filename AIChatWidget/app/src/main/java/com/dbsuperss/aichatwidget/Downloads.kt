package com.dbsuperss.aichatwidget

import android.app.DownloadManager
import android.content.Context
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.widget.Toast
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.MainScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** 첨부 파일을 '다운로드' 폴더로 받는다(시스템 내려받기 알림 표시). */
object Downloads {
    fun start(context: Context, agent: Agent, attachment: Attachment) {
        val app = context.applicationContext
        Toast.makeText(context, "${attachment.name} 내려받는 중", Toast.LENGTH_SHORT).show()
        MainScope().launch {
            val result = withContext(Dispatchers.IO) {
                runCatching { agent.client(Http(app), Store(app)).download(attachment) }
            }
            result.mapCatching { t ->
                val safe = t.name.replace(Regex("[\\\\/:*?\"<>|]"), "_").ifBlank { "attachment" }
                val req = DownloadManager.Request(Uri.parse(t.url))
                    .setTitle(safe)
                    .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED)
                // Android 9 이하는 공용 다운로드 폴더에 쓰려면 저장소 권한이 필요하다
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) req.setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS, safe)
                else req.setDestinationInExternalFilesDir(app, Environment.DIRECTORY_DOWNLOADS, safe)
                t.mime?.let { req.setMimeType(it) }
                t.headers.forEach { (k, v) -> req.addRequestHeader(k, v) }
                (app.getSystemService(Context.DOWNLOAD_SERVICE) as DownloadManager).enqueue(req)
            }.onFailure { e ->
                Toast.makeText(app, "내려받지 못했어요: ${e.message ?: e.javaClass.simpleName}", Toast.LENGTH_LONG).show()
            }
        }
    }
}
