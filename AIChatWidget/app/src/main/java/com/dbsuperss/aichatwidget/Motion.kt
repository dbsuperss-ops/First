package com.dbsuperss.aichatwidget

import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.view.MotionEvent
import android.view.View
import androidx.dynamicanimation.animation.DynamicAnimation
import androidx.dynamicanimation.animation.SpringAnimation
import androidx.dynamicanimation.animation.SpringForce

/**
 * 손끝에 반응하는 스프링 물리.
 * transform(크기, 위치)과 투명도만 움직이고, 시스템에서 애니메이션을 끄면(동작 줄이기) 바로 최종 상태로 간다.
 */
object Motion {
    /** 시스템 '애니메이션 제거'·배율 0이면 false */
    fun enabled(): Boolean = ValueAnimator.areAnimatorsEnabled()

    fun spring(
        view: View,
        property: DynamicAnimation.ViewProperty,
        target: Float,
        stiffness: Float = SpringForce.STIFFNESS_MEDIUM,
        damping: Float = SpringForce.DAMPING_RATIO_MEDIUM_BOUNCY,
        velocity: Float = 0f,
        end: (() -> Unit)? = null,
    ) {
        @Suppress("UNCHECKED_CAST")
        val running = (view.getTag(R.id.motion_springs) as? HashMap<DynamicAnimation.ViewProperty, SpringAnimation>)
            ?: HashMap<DynamicAnimation.ViewProperty, SpringAnimation>().also { view.setTag(R.id.motion_springs, it) }
        running.remove(property)?.cancel()
        if (!enabled()) {
            when (property) {
                DynamicAnimation.SCALE_X -> view.scaleX = target
                DynamicAnimation.SCALE_Y -> view.scaleY = target
                DynamicAnimation.TRANSLATION_X -> view.translationX = target
                DynamicAnimation.TRANSLATION_Y -> view.translationY = target
                DynamicAnimation.ALPHA -> view.alpha = target
                DynamicAnimation.ROTATION -> view.rotation = target
            }
            end?.invoke()
            return
        }
        val anim = SpringAnimation(view, property, target).apply {
            spring.stiffness = stiffness
            spring.dampingRatio = damping
            setStartVelocity(velocity)
            if (end != null) addEndListener { _, canceled, _, _ -> if (!canceled) end() }
        }
        running[property] = anim
        anim.start()
    }

    fun scale(view: View, target: Float, stiffness: Float = SpringForce.STIFFNESS_MEDIUM, damping: Float = SpringForce.DAMPING_RATIO_MEDIUM_BOUNCY) {
        spring(view, DynamicAnimation.SCALE_X, target, stiffness, damping)
        spring(view, DynamicAnimation.SCALE_Y, target, stiffness, damping)
    }

    /** 누르면 살짝 들어갔다가, 떼면 스프링으로 튀어나온다. 클릭 처리는 그대로 둔다. */
    @SuppressLint("ClickableViewAccessibility")
    fun pressable(vararg views: View, depth: Float = 0.92f) {
        views.forEach { v ->
            v.setOnTouchListener { view, e ->
                when (e.actionMasked) {
                    MotionEvent.ACTION_DOWN -> scale(view, depth, SpringForce.STIFFNESS_HIGH, SpringForce.DAMPING_RATIO_NO_BOUNCY)
                    MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL ->
                        scale(view, 1f, SpringForce.STIFFNESS_MEDIUM, SpringForce.DAMPING_RATIO_HIGH_BOUNCY)
                }
                false
            }
        }
    }

    /** 새 요소가 아래에서 통통 튀며 나타난다. */
    fun popIn(view: View, fromY: Float, delayMs: Long = 0) {
        if (!enabled()) return
        view.alpha = 0f
        view.translationY = fromY
        view.scaleX = 0.94f
        view.scaleY = 0.94f
        view.postDelayed({
            view.animate().alpha(1f).setDuration(160).start()
            spring(view, DynamicAnimation.TRANSLATION_Y, 0f, SpringForce.STIFFNESS_LOW, SpringForce.DAMPING_RATIO_MEDIUM_BOUNCY)
            scale(view, 1f, SpringForce.STIFFNESS_LOW, SpringForce.DAMPING_RATIO_MEDIUM_BOUNCY)
        }, delayMs)
    }

    /** 보내기를 누르면 살짝 튕기는 반동. */
    fun kick(view: View) {
        if (!enabled()) return
        view.scaleX = 0.78f
        view.scaleY = 0.78f
        scale(view, 1f, SpringForce.STIFFNESS_MEDIUM, SpringForce.DAMPING_RATIO_HIGH_BOUNCY)
        spring(view, DynamicAnimation.TRANSLATION_Y, 0f, SpringForce.STIFFNESS_MEDIUM, SpringForce.DAMPING_RATIO_HIGH_BOUNCY, velocity = -1400f)
    }
}
