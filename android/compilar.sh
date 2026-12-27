#!/usr/bin/env bash
# Compila y firma app/botonera.apk sin Gradle. Se corre desde Git Bash:  bash android/compilar.sh
set -euo pipefail
cd "$(dirname "$0")"
H=../herramientas   # la llena herramientas.ps1 -Android
export JAVA_HOME="$(cd "$H"/jdk/jdk-17* && pwd -W)"
JAVA="$JAVA_HOME/bin"
BT="$H/bt/android-14"
LIB="$H/p23/android-6.0/android.jar"
S=salida
rm -rf "$S"; mkdir -p "$S/clases" ../app firma

"$BT/aapt2.exe" compile --dir res -o "$S/res.zip"
"$BT/aapt2.exe" link -I "$LIB" --manifest AndroidManifest.xml --min-sdk-version 23 --target-sdk-version 23 -o "$S/base.apk" "$S/res.zip"
"$JAVA/javac.exe" -nowarn -Xlint:-options -encoding UTF-8 -source 8 -target 8 -bootclasspath "$LIB" -d "$S/clases" src/com/botonera/*.java
"$JAVA/java.exe" -cp "$BT/lib/d8.jar" com.android.tools.r8.D8 --release --min-api 23 --lib "$LIB" --output "$S" $(find "$S/clases" -name '*.class' | sed 's/\$/$/g')
(cd "$S" && "$JAVA/jar.exe" uf0M base.apk classes.dex 2>/dev/null || "$JAVA/jar.exe" -uf base.apk classes.dex)
"$BT/zipalign.exe" -f 4 "$S/base.apk" "$S/alineada.apk"

# La firma se crea una sola vez: con otra firma, Android obliga a desinstalar antes de actualizar.
if [ ! -f firma/botonera.jks ]; then
  openssl rand -hex 24 | tr -d '\r\n' > firma/contrasena.txt
  "$JAVA/keytool.exe" -genkeypair -keystore firma/botonera.jks -storepass:file firma/contrasena.txt -alias botonera \
    -keyalg RSA -keysize 2048 -validity 12000 -dname "CN=Botonera" 2>/dev/null
fi
"$JAVA/java.exe" -jar "$BT/lib/apksigner.jar" sign --ks firma/botonera.jks --ks-pass file:firma/contrasena.txt --out ../app/botonera.apk "$S/alineada.apk"
rm -f ../app/botonera.apk.idsig
ls -l ../app/botonera.apk
