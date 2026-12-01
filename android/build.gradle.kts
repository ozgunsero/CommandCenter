// Proje düzeyi. Eklenti sürümleri gradle/libs.versions.toml dosyasında.
plugins {
    alias(libs.plugins.android.application) apply false
    alias(libs.plugins.kotlin.compose) apply false
    alias(libs.plugins.kotlin.serialization) apply false
}
