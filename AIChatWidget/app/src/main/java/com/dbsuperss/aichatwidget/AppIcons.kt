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
            // 투명 여백을 잘라 내 Duet·Dots 로고가 칸 안에서 같은 크기로 보이게
            val b = drawable(context, agent)?.let { fill(render(it, sizePx * 2), sizePx) }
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

    private val speakerCache = HashMap<String, Bitmap>()

    /** 토론 탭 아이콘: Doets 앱 아이콘(두 점과 곡선) */
    fun debateBitmap(context: Context, sizePx: Int): Bitmap? = synchronized(speakerCache) {
        speakerCache.getOrPut("debate-$sizePx") {
            // 남색 둥근 사각형 위에 전경(두 점과 곡선). 전경은 108 중 가운데 72만 쓰므로 그만큼 키워 그린다.
            val b = Bitmap.createBitmap(sizePx, sizePx, Bitmap.Config.ARGB_8888)
            val c = Canvas(b)
            val bg = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply { color = context.getColor(R.color.doets_icon_background) }
            c.drawRoundRect(0f, 0f, sizePx.toFloat(), sizePx.toFloat(), sizePx * 0.28f, sizePx * 0.28f, bg)
            val fg = context.getDrawable(R.drawable.ic_doets_foreground)!!
            val over = (sizePx * 0.25f).toInt()
            fg.setBounds(-over, -over, sizePx + over, sizePx + over)
            fg.draw(c)
            b
        }
    }

    /**
     * 토론 발언자 아이콘. 사회는 Duet 로고, 토론자는 설치된 Claude·ChatGPT 앱 아이콘,
     * 앱이 없으면 첫 글자를 넣은 동그라미.
     */
    fun speaker(context: Context, who: Speaker, sizePx: Int): Bitmap = synchronized(speakerCache) {
        speakerCache.getOrPut("${who.name}-$sizePx") {
            val pkg = when (who) {
                Speaker.HOST -> null
                Speaker.CLAUDE -> "com.anthropic.claude"
                Speaker.GPT -> "com.openai.chatgpt"
            }
            val icon = if (pkg == null) drawable(context, Agent.DUET) else launcherIcon(context, pkg)
            icon?.let { render(it, sizePx) } ?: letter(who, sizePx)
        }
    }

    private fun launcherIcon(context: Context, pkg: String): Drawable? {
        val pm = context.packageManager
        return runCatching {
            pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER).setPackage(pkg), 0)
                .firstOrNull()?.loadIcon(pm)
        }.getOrNull()
    }

    private fun letter(who: Speaker, size: Int): Bitmap {
        val b = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        val bg = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply {
            color = when (who) {
                Speaker.HOST -> 0xFF101B32.toInt()
                Speaker.CLAUDE -> 0xFFD97757.toInt()
                Speaker.GPT -> 0xFF10A37F.toInt()
            }
        }
        c.drawCircle(size / 2f, size / 2f, size / 2f, bg)
        val fg = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply {
            color = 0xFFFFFFFF.toInt()
            textSize = size * 0.55f
            textAlign = android.graphics.Paint.Align.CENTER
            isFakeBoldText = true
        }
        c.drawText(who.label.take(1), size / 2f, size / 2f - (fg.descent() + fg.ascent()) / 2, fg)
        return b
    }

    /** 앱을 새로 깔거나 지웠을 때 다시 찾도록 */
    fun clear() {
        synchronized(cache) { cache.clear() }
        synchronized(speakerCache) { speakerCache.clear() }
    }

    /** 보이는 부분(투명하지 않은 곳)만 남겨 size 칸을 꽉 채우도록 늘린다. 가로세로 비율은 지킨다. */
    internal fun fill(src: Bitmap, size: Int): Bitmap {
        var l = src.width; var t = src.height; var r = -1; var b = -1
        for (y in 0 until src.height) for (x in 0 until src.width) {
            if ((src.getPixel(x, y) ushr 24) > 16) {
                if (x < l) l = x
                if (x > r) r = x
                if (y < t) t = y
                if (y > b) b = y
            }
        }
        val out = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        if (r < l || b < t) return out
        val w = r - l + 1f
        val h = b - t + 1f
        val scale = size / maxOf(w, h)
        val dw = w * scale
        val dh = h * scale
        val dst = android.graphics.RectF((size - dw) / 2, (size - dh) / 2, (size + dw) / 2, (size + dh) / 2)
        Canvas(out).drawBitmap(src, android.graphics.Rect(l, t, r + 1, b + 1), dst, android.graphics.Paint(android.graphics.Paint.FILTER_BITMAP_FLAG or android.graphics.Paint.ANTI_ALIAS_FLAG))
        return out
    }

    private fun render(d: Drawable, size: Int): Bitmap {
        val b = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val c = Canvas(b)
        d.setBounds(0, 0, size, size)
        d.draw(c)
        return b
    }
}
