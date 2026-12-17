package com.dbsuperss.aichatwidget

import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.drawable.Drawable

/**
 * 탭에 쓸 로고: 폰에 설치된 앱의 아이콘을 그대로 가져온다(로고 파일을 앱에 넣지 않는다).
 * Duet은 이름에 "Duet"이 들어간 Anthropic 앱, 없으면 Claude 앱.
 * Dots는 따로 앱이 없어서(ChatGPT 앱 안의 탭) 사용자가 준 Dots 캐릭터 이미지를 쓴다.
 * 어느 앱도 없으면 null을 돌려주고, 화면은 글자 이름으로 대신한다.
 */
object AppIcons {
    private val cache = HashMap<Agent, Bitmap?>()

    /** 렌더링 테스트처럼 앱이 설치돼 있지 않은 환경에서 쓸 대체 아이콘 */
    @Volatile var override: Map<Agent, Bitmap>? = null

    fun bitmap(context: Context, agent: Agent, sizePx: Int): Bitmap? {
        override?.get(agent)?.let { return it }
        synchronized(cache) {
            if (cache.containsKey(agent)) return cache[agent]
            val b = drawable(context, agent)?.let { render(it, sizePx) }
            cache[agent] = b
            return b
        }
    }

    fun drawable(context: Context, agent: Agent): Drawable? {
        if (agent == Agent.DOTS) return context.getDrawable(R.drawable.logo_dots)
        val pm = context.packageManager
        val launchers = runCatching {
            pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0)
        }.getOrDefault(emptyList())
        val pick = when (agent) {
            Agent.DUET -> launchers.firstOrNull {
                it.activityInfo.packageName.startsWith("com.anthropic.") &&
                    it.loadLabel(pm).toString().contains("Duet", ignoreCase = true)
            } ?: launchers.firstOrNull { it.activityInfo.packageName == "com.anthropic.claude" }
            Agent.DOTS -> null
        }
        return pick?.loadIcon(pm)
    }

    /** 앱을 새로 깔거나 지웠을 때 다시 찾도록 */
    fun clear() = synchronized(cache) { cache.clear() }

    private fun render(d: Drawable, size: Int): Bitmap {
        val b = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        d.setBounds(0, 0, size, size)
        d.draw(c)
        return b
    }
}
