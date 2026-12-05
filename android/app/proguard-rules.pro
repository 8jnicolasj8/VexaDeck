# kotlinx.serialization keeps its generated serializers via metadata; R8 needs
# the rules the library ships plus these for the app's @Serializable models.
-keepattributes *Annotation*, InnerClasses
-dontnote kotlinx.serialization.**

-keepclassmembers class app.vexadeck.android.data.** {
    *** Companion;
}
-keepclasseswithmembers class app.vexadeck.android.data.** {
    kotlinx.serialization.KSerializer serializer(...);
}

# OkHttp ships its own consumer rules; keep the optional OkHttp internals quiet.
-dontwarn okhttp3.internal.platform.**
-dontwarn org.conscrypt.**
-dontwarn org.bouncycastle.**
-dontwarn org.openjsse.**
