-keepattributes *Annotation*, InnerClasses
-keepclassmembers class com.seroteknoloji.commandcenter.** { *** Companion; }
-keepclasseswithmembers class com.seroteknoloji.commandcenter.** { kotlinx.serialization.KSerializer serializer(...); }
-dontwarn org.conscrypt.**
-dontwarn org.bouncycastle.**
-dontwarn org.openjsse.**

# ML Kit / CameraX: bileşenler manifest meta-data üzerinden yansımayla yüklenir.
# R8 bunları silerse BarcodeScanning.getClient() NPE ile çöker (release QR tarayıcı hatası).
-keep class com.google.mlkit.** { *; }
-keep class com.google.android.gms.internal.mlkit_vision_barcode.** { *; }
-keep class com.google.android.gms.internal.mlkit_vision_barcode_bundled.** { *; }
-keep class com.google.android.gms.internal.mlkit_vision_common.** { *; }
-keep class com.google.android.gms.internal.mlkit_common.** { *; }
-keep class com.google.firebase.components.** { *; }
-keep class * implements com.google.firebase.components.ComponentRegistrar { *; }
-dontwarn com.google.mlkit.**
