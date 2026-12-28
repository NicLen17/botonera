# Botonera

Una tablet Android vieja como panel de la PC con Windows: hora, uso y temperatura, volumen, música, programas y energía. También permite ver la pantalla de la PC, manejarla, contestar los permisos de Claude Code y recibir las notificaciones de Windows.

![El panel](docs/panel.png)

- **PC** (`Botonera.exe`): vive junto al reloj de Windows, sirve la interfaz y ejecuta los botones.
- **Tablet** (`botonera.apk`): muestra esa interfaz a pantalla completa. Es su pantalla de inicio, así que aparece sola al encender.

Funciona por el cable USB o por el wifi de casa, y se reconecta sola. Sin nube, sin cuentas y sin servicios de terceros.

## Qué hace falta

| | Mínimo | Probado en |
|---|---|---|
| PC | Windows 10 u 11 de 64 bits, con .NET Framework 4.8 (ya viene) | Windows 11 Pro |
| Tablet | Android 6 o posterior, con WebView actualizado | Una de 1024 × 600, Android 6, WebView 86 |
| Placa de video | Ninguna en especial | AMD Radeon RX 7900 XT |

El uso y la temperatura de la placa se leen del controlador de AMD. Con otra marca, esa medida no aparece y el resto funciona igual. En pantallas de otro tamaño la distribución se adapta, pero no está probada en otra tablet.

## Instalar

En PowerShell, dentro de la carpeta del proyecto:

1. Bajar adb (8 MB, del sitio de Google) y compilar el programa de la PC:

   ```powershell
   powershell -ExecutionPolicy Bypass -File herramientas.ps1
   ```
   ```powershell
   powershell -ExecutionPolicy Bypass -File pc\compilar.ps1
   ```

2. Compilar la app de la tablet. Hace falta [Git para Windows](https://git-scm.com/download/win), y baja 306 MB (JDK 17 y SDK de Android):

   ```powershell
   powershell -ExecutionPolicy Bypass -File herramientas.ps1 -Android
   ```
   ```powershell
   & "$env:ProgramFiles\Git\bin\bash.exe" android/compilar.sh
   ```

3. En la tablet, activar la depuración USB: Ajustes → Información de la tablet → tocar siete veces **Número de compilación**; después, Opciones de desarrollador → **Depuración USB**. Conectarla a la PC, aceptar el aviso e instalar:

   ```powershell
   app\adb\adb.exe install -r app\botonera.apk
   ```

4. Abrir `app\Botonera.exe`. Empareja la tablet sola mientras esté conectada por USB. También se puede desde su ícono → **Emparejar por USB**.

5. En la tablet, tocar Inicio, elegir **Botonera** y **Siempre**.

6. Para usarla por wifi, permitirla en el firewall (pide permiso de administrador):

   ```powershell
   powershell -ExecutionPolicy Bypass -File pc\regla-wifi.ps1
   ```

7. Para que arranque con Windows: ícono de Botonera → **Iniciar con Windows**.

### Pasarla a otra PC

La tablet ya tiene la app, así que el paso 2 no hace falta: hacer los pasos 1, 4 y 6 en la PC nueva y conectar la tablet por USB. Queda emparejada con la última PC a la que se conectó. Para conservar los accesos y las imágenes, copiar `app\config.json` y `app\ui\personajes`.

## Uso diario

| Quiero… | Cómo |
|---|---|
| Cambiar accesos, medidas, imagen o tema | Desde la PC, con el [editor](#editor) |
| Pasar a la imagen siguiente | Tocarla en la tablet |
| Salir del panel en la tablet | Mantener el dedo sobre la hora: ajustes de Android u otras apps |
| Ver o manejar la PC | El ícono del monitor, después de [activarlo](#usar-la-pc-desde-la-tablet) |
| Contestar los permisos de Claude Code | Aparecen solos, después de [activarlo](#permisos-de-claude-code). Los anteriores quedan deslizando hacia la izquierda |
| Apagar, reiniciar o suspender la PC | El ícono de encendido. Hay 5 segundos para cancelar |

**Pantalla:** a los 2 minutos sin tocarla baja el brillo, y vuelve al tocarla. Enchufada a la corriente no se apaga nunca. Solo se apaga si está sin cargador y pasa 10 minutos sin encontrar la PC.

**Batería:** el USB de la PC puede no alcanzar para cargarla (la tablet de prueba perdía entre 450 y 750 mA). Conviene el cargador de pared y wifi. No dejarla dentro del gabinete de la PC: el calor daña la batería.

### Editor

![El editor](docs/editor.png)

Se abre con doble clic en el ícono de Botonera junto al reloj. Con clic derecho → **Crear acceso en el escritorio** queda también a mano ahí. Muestra la tablet en vivo, y cada cambio se guarda solo y le llega en el momento:

- **Accesos** (hasta 16): agregar cualquier programa instalado o un archivo, renombrar, ordenar y quitar.
- **Medidas:** elegir cuáles se ven y en qué orden.
- **Imagen:** elegir una, ninguna o agregar una propia. Conviene que tenga fondo transparente.
- **Tema:** oscuro o claro.

### Usar la PC desde la tablet

Viene apagado. Se activa en el editor, en **Usar la PC desde la tablet**: se elige **Solo ver** o **Ver y controlar**. En la tablet se abre con el ícono del monitor, debajo de la hora.

| En la tablet | En la PC |
|---|---|
| Tocar | Clic (dos veces: doble clic) |
| Mantener y soltar | Clic derecho |
| Mantener y mover | Arrastrar |
| Deslizar | Rueda del mouse |
| Dos dedos | Acercar y recorrer la imagen |

La columna de la izquierda cambia de monitor, acerca y abre un teclado con Ctrl, Alt, Win y flechas. Con **Ctrl**, **Alt**, **Win** o **Mayús** se toca primero esa tecla y después la otra. El acento va antes de la vocal.

- **Tamaño** agranda textos e íconos de la PC (la escala de Windows, por monitor) mientras se la mira. Se recuerda para la próxima, y al salir el monitor vuelve a como estaba. Si Botonera se corta, lo devuelve al abrir de nuevo.
- Va tan rápido como pueda la tablet, hasta 60 imágenes por segundo. Al salir, `app\datos\registro.txt` anota a cuántas llegó.
- Se cierra sola a los 5 minutos sin tocarla, o desde el ícono de Botonera → **Cortar la vista de la tablet**. Mientras está abierta, ese ícono lleva un punto rojo.
- Con la PC bloqueada, o cuando Windows pide permiso de administrador, no se ve ni se maneja: eso se contesta en la PC. Tampoco responden las ventanas abiertas como administrador, como el Administrador de tareas.
- No transmite sonido y no está pensada para juegos ni videos.

### Permisos de Claude Code

Viene apagado. Se activa en el editor, en **Permisos de Claude Code en la tablet**. Cuando Claude Code pide permiso, el pedido aparece encima del panel con un sonido y un destello, y muestra el comando o el archivo completo. Las opciones son **Permitir**, **Rechazar** y **Contestar en la PC**.

- **Permitir** se habilita después de ver el pedido entero, y vale solo para ese pedido. No hay "permitir todo".
- Nada se aprueba solo. Sin respuesta en 5 minutos, sin tablet o con Botonera cerrada, Claude Code pregunta en la PC como siempre.
- En la app de escritorio la pregunta también aparece en la PC y vale lo que se conteste primero.
- Las preguntas con opciones y los planes se contestan en la PC.
- Al activarlo se agrega un [hook `PermissionRequest`](https://code.claude.com/docs/en/hooks) a `.claude\settings.json` de tu usuario, y al apagarlo se saca. Lo demás de ese archivo no cambia, y la versión anterior queda en `app\datos\claude-settings-anterior.json`.

Solo funciona con Claude Code (terminal, app de escritorio y extensiones que usen esa configuración), no con los chats de claude.ai.

### Notificaciones de Windows

Viene apagado. Se activa en el editor, en **Notificaciones de Windows en la tablet**. Si Windows no lo permite, primero hay que habilitar el acceso en Configuración → Privacidad y seguridad → Notificaciones.

- Cada aviso nuevo aparece arriba del panel con un sonido, y todos quedan en la segunda hoja, a la que se llega deslizando hacia la izquierda.
- Se ve qué aplicación avisó. El contenido se pide a la PC recién al tocar el aviso, y no se guarda en ningún lado.
- Muestra los avisos que siguen en el centro de notificaciones de Windows. Desde la tablet no se responden ni se borran.

### El archivo de configuración

El editor guarda en `app\config.json`, que también se puede cambiar a mano. En `abrir` va cualquiera de estos:

| Qué | Ejemplo |
|---|---|
| Programa | `%WINDIR%\\explorer.exe` |
| Acceso directo o juego de Steam | `%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Steam\\Mi juego.url` |
| App de la Microsoft Store | `shell:AppsFolder\\` seguido del AppID que muestra `Get-StartApps` en PowerShell |

Con `argumentos` se le pasan opciones al programa.

## Cuánto consume

| | Procesador | Memoria |
|---|---|---|
| PC (12 hilos, tablet conectada por wifi) | Menos de 0,3 % de un solo hilo | 50 a 60 MB |
| PC, con las notificaciones activadas | 1,4 % de un solo hilo | Lo mismo |
| PC, solo mientras se la mira desde la tablet | Hasta dos tercios de un hilo | Lo mismo |
| Tablet (Android 6) | 1 % | 90 MB |

La PC solo toma mediciones mientras hay una tablet mirando. La interfaz no tiene animaciones continuas ni desenfoques en vivo: el vidrio es una segunda imagen ya desenfocada.

## Seguridad

- La clave (256 bits) se crea en la PC, se guarda cifrada para tu usuario de Windows y pasa a la tablet solo por USB.
- Todo el tráfico va cifrado (TLS). La tablet acepta únicamente el certificado exacto de tu PC, y la PC rechaza a quien no tenga la clave.
- Desde el panel, la tablet manda el identificador de un botón, nunca un comando. Solo se abre lo que está en `config.json`.
- **Ver y controlar** es la excepción: quien tenga la tablet en la mano puede hacer lo mismo que con el mouse y el teclado. Por eso viene apagado y solo se activa en la PC. No pide PIN: si otras personas usan la tablet, conviene dejarlo en **Apagado** o **Solo ver**.
- Los permisos de Claude Code también se contestan sin PIN: con esa opción activada, quien tenga la tablet puede aprobarlos.
- Las notificaciones se pueden leer desde la tablet sin PIN mientras estén activadas.
- El editor atiende únicamente a esta PC, con un pase que cambia en cada arranque. Ni el panel ni la red pueden agregar accesos.
- La PC atiende solo direcciones de redes privadas; el firewall, solo la red local.
- `app\` guarda la clave y `android\firma\` la firma de la app. Ninguna se sube a git: no compartirlas.
- Para cambiar la clave: salir de Botonera, borrar `app\datos\secreto.bin`, abrirla y conectar la tablet por USB.

## Volver atrás

| Qué | Cómo |
|---|---|
| Inicio con Windows | Ícono de Botonera → destildar **Iniciar con Windows** |
| Firewall | `powershell -ExecutionPolicy Bypass -File pc\regla-wifi.ps1 -Quitar` |
| Permisos de Claude Code | En el editor, **Apagado**. Hacerlo antes de borrar esta carpeta |
| Tablet | `app\adb\adb.exe uninstall com.botonera` (vuelve su inicio de siempre) |
| Todo lo de la PC | Salir desde el ícono y borrar esta carpeta |

## Cambiar cosas

- **Interfaz** (`pc\ui`) y **programa de la PC** (`pc\src`): salir de Botonera y correr `pc\compilar.ps1`. No hace falta reinstalar la app.
- **App de la tablet** (`android`): repetir los pasos 2 y 3. No borrar `android\firma`: con otra firma hay que desinstalar antes de actualizar.
- **Imágenes:** además del editor, `python pc\arte.py` convierte los `.svg` de `pc\dibujos`. Si se van a publicar, que sean propias o con una licencia que lo permita.
- **Ver el panel en la PC sin ejecutar nada:** `app\Botonera.exe --demo` y abrir http://localhost:8771.

## Qué no hace

- **Temperatura del procesador.** Sin un controlador con permisos de administrador no hay un dato confiable. El disponible (PawnIO) no tiene una auditoría independiente y FACEIT lo bloquea, así que no se usa.
- **Encender la PC.** Apagada no escucha a la tablet.
- **Funcionar fuera de casa.** No abrir el puerto 8770 en el router. El camino previsto es una red privada (WireGuard o similar) entre la tablet y la PC: la clave, el certificado y el protocolo quedan iguales. Solo se suma la dirección de esa red a la lista que la PC le pasa a la tablet (`Direcciones()` en `pc\src\Usb.cs`, `buscar()` en `Enlace.java`). Si usa un rango distinto de los privados habituales, hay que sumarlo en `EsLocal()` de `Servidor.cs` y en la regla del firewall.

## Licencia

[MIT](LICENSE): se puede usar, modificar y compartir manteniendo el aviso de autoría.
