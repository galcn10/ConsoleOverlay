Console Overlay para Playnite

Un menú superpuesto al estilo consola para Playnite. Pulsa el botón Guide/PS del mando (o un atajo de teclado) mientras juegas: el juego se pausa, aparece un menú encima y puedes volver al juego, hacer una captura, ver tus logros (Achievement Watcher Next, Playnite Achievements o Steam), salir a Playnite, cerrar el juego o apagar el PC, todo desde el sofá y con el mando.

> English: [README.md](README.md)

[Demo video](https://github.com/user-attachments/assets/c1fa10e1-2e8a-4d91-9ffb-3c2d7784b276)

![Menú principal](docs/screenshots/v140_menu.png)
![Logros](docs/screenshots/v140_achievements.png)
![Detalle de un logro](docs/screenshots/v140_achievement_detail.png)
![Ayuda para un logro pendiente](docs/screenshots/v140_achievement_help.png)
![Guía en vídeo dentro del menú](docs/screenshots/v140_video_guide.png)
![Resumen con IA](docs/screenshots/v140_ai_summary.png)
![Descargas (Console Update Center)](docs/screenshots/v140_downloads.png)
![Pantalla de confirmación](docs/screenshots/v140_confirm.png)
![Tarjeta de música](docs/screenshots/music.png)
![Cambiar a](docs/screenshots/changeto.png)
![Galería de capturas](docs/screenshots/captures.png)
![Galería de capturas 2](docs/screenshots/captures_2.png)

https://github.com/user-attachments/assets/9ddb563b-5aff-49cf-886e-8047f501044a

Características
Solo se abre dentro de un juego, como una consola. No hace nada en la pantalla de inicio de Playnite (salvo que actives allí el menú de energía).
Pausa el juego mientras el menú está abierto y silencia solo el audio del juego. Los juegos con anticheat (EasyAntiCheat, BattlEye, Vanguard...) no se pausan, para no perder una partida online.
Menú: volver al juego · captura de pantalla · guardar clip · galería de capturas y clips · logros · ir a Playnite (el juego sigue pausado) · finalizar juego · energía (suspender / reiniciar / apagar).
Menú principal rediseñado (1.4.0): tarjeta «Ahora jugando» con la portada, el tiempo de juego y una barra de logros, el último fotograma del juego como miniatura grande y un fondo que conserva los colores de la carátula.
Logros al estilo consola: trofeos metálicos (bronce, plata, oro, platino), pestañas Todos / Conseguidos / Pendientes y una ficha con rareza, fecha y la captura del momento en que lo conseguiste. Fuentes: Achievement Watcher Next 3.x (en directo), Playnite Achievements o los archivos locales de Steam; «Automático» elige la que tenga datos.
Ayuda para logros pendientes: pulsa A sobre uno para buscar una guía en una ventana de navegador a pantalla completa que se maneja con el mando o, como extras opcionales y experimentales, ver una guía en vídeo dentro del menú (necesita mpv y yt-dlp) o leer un resumen corto con IA.
A tu gusto: la pestaña «Aspecto» de los ajustes permite activar, quitar y reordenar filas, y elegir estilo de filas (Minimalista o Tarjetas), color (uno por fila, un único acento o el blanco clásico), tamaño de texto, ancho de la lista y movimiento reducido.
Pantalla de confirmación: apagar, reiniciar, suspender, finalizar juego y cambiar de juego preguntan en una tarjeta centrada que muestra el juego afectado; «Cancelar» es la opción enfocada.
Descargas: con [Console Update Center](https://github.com/galcn10/ConsoleUpdateCenter) instalado, el botón Start abre su panel de Descargas encima del menú, que queda congelado y difuminado detrás.
Aviso de versión nueva: cuando se publica una versión más reciente, una tarjeta ofrece descargarla e instalarla con una pulsación (Playnite sigue preguntando antes de instalar). Se puede desactivar.
Aspecto nativo: portada de tu biblioteca, vista previa (en directo o último fotograma si está pausado), temporizador de sesión, hora y batería de varios mandos a la vez (DualSense, DualShock, Xbox, Switch Pro, 8BitDo y otros SDL).
Sigue tu tema de Playnite: colores y tipografía se leen del tema que uses (o de la portada del juego), y los iconos de los botones siguen el tipo de mando configurado en el modo fullscreen de Playnite.
Funciona con juegos ejecutados como administrador: abre el menú sin pausar y puede quitar la marca «ejecutar como administrador» si se lo pides.
Programas de capturas: pulsa el atajo de tu programa (GameHQ, NVIDIA App, Steam, Xbox Game Bar...) y localiza los archivos en las carpetas habituales.
Logros de Steam sin plugins extra: lee los archivos locales de Steam (solo lectura) y muestra progreso, rareza y fechas; se vuelven a leer cuando cambian.
Capturas nítidas: la galería y el visor mantienen nítidas las capturas en 4K.
Tarjeta de música: muestra lo que suena (Spotify, SimpMusic, YouTube Music en el navegador, VLC...) con los controles multimedia de Windows y permite pausar y cambiar de canción desde el mando. No necesita cuenta ni red.
Fluido: sin animaciones continuas; los efectos solo actúan sobre la fila seleccionada y durante las transiciones.
15 idiomas: inglés, español, francés, alemán, portugués, italiano, ruso, chino (simplificado), japonés, y seis traducciones beta (sin revisar): polaco, turco, coreano, neerlandés, ucraniano y chino (tradicional). Se usa el idioma de Playnite por defecto y, si no, el de Windows. ¿Ves un error? Corrígelo en lang\xx.txt o avisa en GitHub.
Requisitos
Windows 10 u 11 · Playnite 10. Desarrollado y probado en modo Fullscreen; el modo Escritorio no está probado.
Un mando o un atajo de teclado. Playnite debe tener activado el soporte de mandos para ver el mando (SDL).
Instalación
Descarga ConsoleOverlay_galcn10_x_y_z.pext desde [Releases](https://github.com/galcn10/ConsoleOverlay/releases).
Haz doble clic (o arrástralo sobre Playnite). Playnite pedirá instalar y reiniciar.
Abre Complementos → Ajustes de extensiones → Console Overlay.
Opcional: reproductor de clips en el menú (mpv)

Los clips pueden reproducirse dentro del overlay con mpv, un reproductor gratuito. No va incluido en el plugin. Para activarlo, descarga mpv para Windows y copia mpv.exe (con sus DLL, si las tiene) en una carpeta llamada mpv dentro de la carpeta del plugin (%AppData%\Playnite\Extensions\ConsoleOverlay_galcn10\mpv\). Desde la 1.4.0 también puedes elegir mpv.exe desde los ajustes («Reproductor mpv»), esté donde esté, y así no se pierde al actualizar el plugin. Las guías en vídeo de logros necesitan además yt-dlp. Sin mpv, al elegir un clip se abre con el reproductor de Windows. mpv tiene licencia GPL y se ejecuta como programa aparte; ver THIRD-PARTY-NOTICES.txt.

Primeros pasos
Mando: pulsa el botón Guía/PS (activado de serie) para abrir el menú o volver al juego. Pulsación larga: menú de energía. Si Steam u otro programa ya usa ese botón, desactiva allí su acción o activa la alternativa en Abrir el menú: mantener Select + Start 1 s (desactivada de serie). La primera vez, un aviso lo explica.
Teclado / JoyToKey / Steam Input: los atajos por defecto son Ctrl+Alt+F10 (menú) y Ctrl+Alt+F11 (finalizar juego). Asígnalos a cualquier botón.
Programa de capturas: elige el tuyo en Capturas y clips para que el menú pueda accionarlo.
Qué hace el plugin en tu sistema

Como controla otros programas, esto es exactamente lo que hace:

Acción	Cómo	Para qué
Pausar / reanudar el juego	NtSuspendProcess / NtResumeProcess sobre los procesos del juego	Congelar el juego con el menú abierto
Silenciar el juego	Sesiones de audio de Windows (Core Audio) de los procesos del juego	Silenciar solo el juego, no el sistema
Leer el mando	El SDL2.dll de Playnite y acceso HID de solo lectura para la batería	Botón Guide y nivel de batería
Enviar teclas	keybd_event para los atajos que tú configures	Accionar tu programa de capturas
Registrar atajos	RegisterHotKey (por defecto Ctrl+Alt+F10/F11)	Abrir el menú / finalizar el juego
Mover ventanas	Win32 SetWindowPos, SetForegroundWindow, miniaturas DWM	Mostrar el menú, devolver el juego, vista previa
Finalizar el juego	Cierre normal y, si no responde, forzado. En juegos elevados pide permiso de administrador a Windows (UAC)	«Finalizar juego»
Comandos de energía	cmd /c <comando> con los comandos de los ajustes (por defecto shutdown /r /t 0, shutdown /s /t 0) y la llamada estándar de suspensión	Reiniciar, apagar, suspender
Quitar «ejecutar como administrador»	Edita la marca de compatibilidad del usuario actual en HKCU\...\AppCompatFlags\Layers del exe de ese juego, solo si lo aceptas o activas la opción	Poder pausar el juego
Leer el reproductor	Controles multimedia de Windows (leer lo que suena; enviar pausa, siguiente, anterior)	Mostrar la tarjeta de música y controlarla con el mando
Leer logros	Acceso de solo lectura a la base de datos del plugin Playnite Achievements, a los archivos locales de estadísticas de Steam y al puente local de Achievement Watcher Next	Mostrar logros en el menú
Comprobar si hay versión nueva	Lee installer.yaml de este repositorio en GitHub una vez al día aproximadamente; solo descarga el paquete si pulsas «Descargar e instalar»	Aviso de versión nueva (se puede desactivar)
Ayuda para logros (opcional)	Abre una búsqueda web en su propia ventana de navegador; la guía en vídeo busca en YouTube mediante yt-dlp; el resumen con IA envía el nombre del juego, el del logro y su descripción a un pequeño servicio del autor	Ayuda para logros pendientes
Ajuste de Playnite	Mientras hay un juego en marcha, «El botón Guide enfoca Playnite» queda limitado a «solo cuando no hay juego» y se restaura al terminar	Si no, Playnite saltaría al pulsar el botón

No recoge datos, no necesita cuenta y no modifica archivos de los juegos. La red solo se usa para lo que indica la tabla: la comprobación de versión nueva y, si la usas, la ayuda para logros. Todo lo que guarda está en la carpeta de datos del plugin.

Limitaciones conocidas
Los juegos en pantalla completa exclusiva real pueden mostrar la vista previa en negro.
Algunos juegos se minimizan al perder el foco; el plugin los recupera, pero el comportamiento varía.
Un Playnite normal (sin elevar) no puede pausar ni cerrar un juego elevado: usa las opciones del plugin, ejecuta Playnite como administrador o quita la marca.
Los juegos con anticheat no se pausan por defecto (ajuste No pausar juegos con anticheat).
Compilar desde el código

Requiere el SDK de .NET. Desde esta carpeta:

dotnet build -c Release

La salida (bin\Release\) contiene ConsoleOverlay.dll, extension.yaml, icon.png, LICENSE y THIRD-PARTY-NOTICES.txt. Empaquétalo con el Toolbox de Playnite: Toolbox.exe pack "bin\Release" "out".

Licencia y créditos

Licencia MIT — Copyright (c) 2026 galcn10. Ver LICENSE.

Gracias al autor de GameHQ por el aviso que permitió mejorar la nitidez de las capturas en 4K.

Apoyo

Es gratuito y lo seguirá siendo. Si te resulta útil y quieres darme las gracias, puedes invitarme a un café:

Apóyame en Ko-fi

Los componentes de terceros y sus avisos están en THIRD-PARTY-NOTICES.txt: iconos de Lucide / Feather y PlayniteNextOverlay (las consultas de solo lectura a la base de datos de Playnite Achievements).

Marcas

«PlayStation» y «DualSense» son marcas de Sony Interactive Entertainment; «Xbox», de Microsoft; «Steam», de Valve; «Nintendo» y «Switch», de Nintendo; GameHQ, NVIDIA y el resto de nombres son marcas de sus propietarios. Se citan solo para indicar con qué hardware y programas es compatible. Este proyecto no está afiliado, respaldado ni patrocinado por ninguno de ellos y no usa sus logotipos ni su material gráfico.
