plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}
android {
    namespace = "dev.tabletusb.pen"
    compileSdk = 36
    buildToolsVersion = "35.0.0"
    defaultConfig {
        applicationId = "dev.tabletusb.pen"
        minSdk = 26
        targetSdk = 36
        versionCode = 15
        versionName = "0.1.0"
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    buildTypes.named("release") {
        isDebuggable = false
        if (providers.gradleProperty("tabletPenReviewSigning").orNull == "true") {
            signingConfig = signingConfigs.getByName("debug")
        }
    }
}
val licenseAssets = tasks.register<Sync>("prepareLicenseAssets") {
    from(rootProject.file("../LICENSE"))
    from(rootProject.file("../COPYRIGHT"))
    into(layout.buildDirectory.dir("generated/licenseAssets"))
}
android.sourceSets.getByName("main").assets.srcDir(layout.buildDirectory.dir("generated/licenseAssets"))
tasks.named("preBuild") { dependsOn(licenseAssets) }
kotlin {
    compilerOptions.jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17)
}
dependencies {
    implementation("org.jetbrains.kotlin:kotlin-stdlib:2.3.20")
    testImplementation("junit:junit:4.13.2")
}
