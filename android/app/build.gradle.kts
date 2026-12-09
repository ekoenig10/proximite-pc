plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "fr.koenig.proxkey"
    compileSdk = 34

    defaultConfig {
        applicationId = "fr.koenig.proxkey"
        minSdk = 31          // Android 12+ (S24 FE : Android 14/15)
        targetSdk = 34
        versionCode = 10205
        versionName = "1.2.5"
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
    lint { checkReleaseBuilds = false; abortOnError = false }
}

dependencies {
    // Scanner QR Google (Play Services), sans permission CAMERA pour l'appli
    implementation("com.google.android.gms:play-services-code-scanner:16.1.0")
    // Vérification minisign (Ed25519) des mises à jour
    implementation("org.bouncycastle:bcprov-jdk18on:1.79")
}