plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    // 기기 없이 레이아웃을 이미지로 렌더링해 디자인을 확인(./gradlew recordPaparazziDebug)
    id("app.cash.paparazzi")
}

android {
    namespace = "com.dbsuperss.aichatwidget"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.dbsuperss.aichatwidget"
        minSdk = 26
        targetSdk = 35
        versionCode = 29
        versionName = "3.7"
    }

    // 업데이트 설치가 막히지 않도록 항상 같은 키로 서명(개인 사이드로드용 디버그 키)
    signingConfigs {
        getByName("debug") {
            storeFile = file("widget-debug.keystore")
            storePassword = "android"
            keyAlias = "androiddebugkey"
            keyPassword = "android"
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            // 개인용 사이드로드 빌드: 디버그 키로 서명해 바로 설치할 수 있게 함
            signingConfig = signingConfigs.getByName("debug")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
}

dependencies {
    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.work:work-runtime-ktx:2.9.1")
    implementation("androidx.dynamicanimation:dynamicanimation:1.0.0")
    implementation("androidx.webkit:webkit:1.12.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.8.1")
    testImplementation("junit:junit:4.13.2")
}

// 설치 파일 이름에 버전을 넣는다: 빌드 결과는 Doets-<버전>-debug.apk
val appVersion = android.defaultConfig.versionName
base.archivesName.set("Doets-$appVersion")

// gradle dist → dist/Doets-<버전>.apk (폰에 보낼 설치 파일)
tasks.register<Copy>("dist") {
    dependsOn("assembleDebug")
    from(layout.buildDirectory.dir("outputs/apk/debug"))
    include("Doets-$appVersion-debug.apk")
    into(rootProject.file("dist"))
    rename { "Doets-$appVersion.apk" }
}
