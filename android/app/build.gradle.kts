plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("io.gitlab.arturbosch.detekt")
}

android {
    namespace = "fr.koenig.proxkey"
    compileSdk = 34

    defaultConfig {
        applicationId = "fr.koenig.proxkey"
        minSdk = 31          // Android 12+ (S24 FE : Android 14/15)
        targetSdk = 34
        versionCode = 10301
        versionName = "1.3.1"
    }

    buildFeatures { buildConfig = true }

    signingConfigs {
        create("release") {
            // Keystore dedie, hors depot : chemin et mot de passe fournis par build.sh (variables d'environnement)
            storeFile = file(System.getenv("PXK_KEYSTORE") ?: "../keystore/proxkey-release.jks")
            storePassword = System.getenv("PXK_KS_PASS")
            keyAlias = "proxkey"
            keyPassword = System.getenv("PXK_KS_PASS")
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName("release")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    lint {
        checkReleaseBuilds = true
        abortOnError = true
        warningsAsErrors = false
    }

    sourceSets {
        getByName("test") {
            resources.srcDir("${rootProject.projectDir}/../testdata")
        }
    }
}

detekt {
    buildUponDefaultConfig = true
    allRules = false
    parallel = true
    config.setFrom(files("${rootProject.projectDir}/config/detekt/detekt.yml"))
}

tasks.withType<io.gitlab.arturbosch.detekt.Detekt>().configureEach {
    jvmTarget = "17"
}

dependencies {
    // Scanner QR Google (Play Services), sans permission CAMERA pour l'appli
    implementation("com.google.android.gms:play-services-code-scanner:16.1.0")
    // Vérification minisign (Ed25519) des mises à jour
    implementation("org.bouncycastle:bcprov-jdk18on:1.79")

    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303")
    detektPlugins("io.gitlab.arturbosch.detekt:detekt-formatting:1.23.7")
}