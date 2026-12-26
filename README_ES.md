# RRCA – Rob's Race Crew Advanced

**La extensión para Crew Chief 4.0 con IA de verdad.**

[![Descargas](https://img.shields.io/github/downloads/JoshuaGerke/RobertsCrewChiefAdvanced/total?label=Descargas&color=b9ef35)](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest)

[English](README.md) · [Deutsch](README_DE.md) · **Español**

**Radio opcional bajo demanda:** Mantén los avisos clásicos de Crew Chief con IA solo cuando preguntes, o silencia todos los avisos automáticos sin perder las preguntas a la IA. [Modos de radio y controles (en inglés)](docs/radio-output-modes.md).

> **Novedades de Alpha 0.56 – diferencias en continuo, avisos clave hasta que los hayas oído.**
>
> - **Diferencias en continuo durante el duelo.** Ben sigue sin pausa al de delante y al de detrás. Avisa cuando te acercas, cuando el de delante pierde tiempo, cuando estás a tiro y cuando los dos de delante cambian de posición, y da la situación más o menos una vez por vuelta. Si está en juego la victoria o el podio, lo dice. Con amarilla local las diferencias siguen con calma; solo espera la orden de atacar. ¿Demasiado o muy poco? Di «distancias menos a menudo» o «distancias más a menudo».
> - **Tiempos bien pronunciados en alemán.** En la radio en alemán la voz recibe ahora los tiempos, las diferencias y los números en palabras. Antes se trababa con cifras como «1:48,788».
> - **Avisos clave hasta que los hayas oído.** Tu posición, las últimas vueltas, tu propio abandono y los abandonos y paradas de la parrilla quedan en espera hasta que se oyen o dejan de ser ciertos. Antes se perdían si la radio estaba ocupada o Sara interrumpía. Si se hace tarde, llega solo la versión corta con la situación actual.
> - **Meta y balance correctos.** Si cruzas la meta en paralelo con otro coche, el aviso espera un momento hasta que el orden es firme. El spotter ya no corta el aviso de meta ni el balance, y una vuelta anulada justo en la línea no cuenta como tu mejor vuelta.
> - **Menos falsas alarmas.** Ya no hay «trompo» para coches cuya posición en pista solo da saltos. En un duelo cerrado no hay avisos de neumáticos fríos y la velocidad punta es una frase corta.
> - **Más exacto en cada simulador.** RaceRoom: posición correcta en tu clase con parrillas mixtas y aviso de tu propio abandono. LMU con varias clases: «verde» solo cuando tu coche puede salir. AMS2: tu abandono ya no cuenta como llegada. iRacing: vuelven los nombres de las curvas; faltaban desde que el juego envía los nombres de los circuitos entre comillas. En todos los simuladores el safety car ya no cuenta como rival y las vueltas con full course yellow ya no falsean mejor vuelta y consumo.
> - **Respuestas más rápidas si las quieres.** Las respuestas rápidas pueden usar el acceso exprés de OpenRouter. Ahorra unos 0,15 segundos, pero allí cada petición cuesta el doble. El acceso exprés viene desactivado. Para activarlo: **IA y radio** → **Modelos y respuestas** → **Acceso exprés (OpenRouter)** → **Sí · más rápido, doble precio** y reinicia Crew Chief.
> - **Deseos solo para ahora.** Si dices «solo para esta sesión», el equipo ya no lo guarda para siempre.
>
> Las novedades anteriores, de Alpha 0.32 a 0.54, están en [14. Historial de versiones](#14-historial-de-versiones).
>
> **Órdenes por radio mientras conduces.** Pulsa el botón de radio y di:
>
> | Di | Qué pasa |
> |---|---|
> | **«Spotter apagado»** / **«Spotter activado»** | Solo los avisos laterales de Sara (izquierda, derecha, libre). Amarillas, accidentes, coches lentos y safety car los avisa siempre. |
>
> Se aplica al momento y dura hasta que reinicies RRCA, también al pasar de la clasificación a la carrera y en el modo de spotter realista. Ya no hay cantidad de radio: el equipo habla siempre según la carrera. Los eventos llegan al momento, el coche de delante y el de detrás más a menudo, aún más en un duelo, y lo técnico cuando hay hueco.

RRCA es una extensión gratuita y no oficial para [Crew Chief V4](https://gitlab.com/mr_belowski/CrewChiefV4). Te da un equipo de boxes con tres voces con el que puedes hablar durante la carrera:

- **Ben** observa la carrera y se ocupa de la estrategia.
- **Mik** es tu ingeniero de pista para el coche, los neumáticos y el combustible.
- **Sara** es tu spotter y te avisa de los coches que tienes al lado. Funciona directamente en tu PC y nunca espera a internet.

Pulsas un botón del volante, preguntas con palabras normales y el equipo responde con los datos en directo de tu simulador. Si el simulador no ofrece un dato, el equipo lo dice en lugar de inventarlo.

> **Versión de prueba.** El equipo habla **español, inglés o alemán**, tú eliges. La ventana del programa está en los mismos tres idiomas y se adapta al idioma de Windows. Los mensajes pueden ser incorrectos, llegar tarde o faltar. Solo para simuladores de carreras.

> **Simuladores.** RRCA está mejor ajustado para **iRacing**, **Automobilista 2**, **RaceRoom** y **Le Mans Ultimate**. Con estos simuladores probamos cada versión en carreras reales. **Assetto Corsa EVO** es compatible, pero aún está menos probado. Los demás simuladores compatibles con Crew Chief también funcionan, pero todavía están menos pulidos.

**[Descargar la versión actual](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest)** · La descarga incluye además una guía ilustrada paso a paso: `GUIA_RRCA_ES.pdf`.

RRCA es gratis. Si te ha mejorado la carrera y te sobran cinco euros, puedes [invitarnos a un café en Ko-fi](https://ko-fi.com/robertscrewchiefadvanced).

---

## Contenido

1. [Qué necesitas](#1-qué-necesitas)
2. [¿Qué son OpenRouter y ElevenLabs?](#2-qué-son-openrouter-y-elevenlabs)
3. [¿Cuánto cuesta?](#3-cuánto-cuesta)
4. [Crear tu clave de OpenRouter](#4-crear-tu-clave-de-openrouter)
5. [Crear tu clave de ElevenLabs](#5-crear-tu-clave-de-elevenlabs)
6. [Instalar RRCA](#6-instalar-rrca)
7. [Configurar RRCA](#7-configurar-rrca)
8. [Tu primera prueba](#8-tu-primera-prueba)
9. [Problemas y soluciones](#9-problemas-y-soluciones)
10. [Datos y privacidad](#10-datos-y-privacidad)
11. [Actualizar, desinstalar e informar de errores](#11-actualizar-desinstalar-e-informar-de-errores)
12. [Detalles técnicos](#12-detalles-técnicos)
13. [Licencia y agradecimientos](#13-licencia-y-agradecimientos)
14. [Historial de versiones](#14-historial-de-versiones)

---

## 1. Qué necesitas

- Un PC con Windows de 64 bits (probado en Windows 11). Windows 10 y 11 suelen traer ya los dos componentes de Microsoft que necesita RRCA: **.NET Framework 4.8** y **Microsoft Edge WebView2 Runtime**. Si falta alguno, RRCA te avisa; descárgalo solo desde microsoft.com.
- Un simulador compatible con Crew Chief, por ejemplo RaceRoom, Automobilista 2, Assetto Corsa Competizione, iRacing, rFactor 2 o Le Mans Ultimate.
- Un **micrófono** (el de los auriculares sirve) y un **botón libre en el volante** para hablar con el equipo.
- **Conexión a internet** mientras conduces.
- Dos cuentas en línea: **OpenRouter** y **ElevenLabs**. Abajo se explican paso a paso.

**No** necesitas saber programar, ni Python, ni SimHub ni nada más.

## 2. ¿Qué son OpenRouter y ElevenLabs?

RRCA es gratuito. Para entender tus preguntas y hablar con voces naturales utiliza dos servicios en línea. Abres una cuenta en cada uno, cargas una pequeña cantidad de saldo y RRCA usa ese saldo. El dinero va a esos servicios, no a nosotros.

| Servicio | Qué hace por ti | Web |
|---|---|---|
| **OpenRouter** | El "cerebro". Convierte tu pregunta hablada en texto y permite que Ben y Mik piensen una respuesta adecuada. OpenRouter es un mercado que da acceso a muchos modelos de IA con una sola cuenta y un solo saldo. | [openrouter.ai](https://openrouter.ai) |
| **ElevenLabs** | Las "voces". Convierte las respuestas del equipo en habla natural, para que Ben, Mik y Sara suenen como personas reales. | [elevenlabs.io](https://elevenlabs.io) |

Cada servicio te da una **clave API**. Es una contraseña larga de letras y números que copias una vez en RRCA para que pueda usar tu cuenta. Trátala como una contraseña: nunca la publiques en un foro ni la muestres en una captura de pantalla.

## 3. ¿Cuánto cuesta?

Precios de **noviembre de 2026**. Los precios cambian; compruébalos en las webs de los proveedores antes de pagar. Se cobra en dólares estadounidenses.

**OpenRouter** (saldo prepago, pagas lo que usas)
- Compras saldo por adelantado, por ejemplo 10 USD. Al pagar con tarjeta, OpenRouter añade una comisión del 5,5 % (mínimo 0,80 USD).
- Para las respuestas por radio, RRCA usa por defecto un modelo rápido y barato, y uno más potente solo para análisis más largos cuando estás parado en boxes. El reconocimiento de voz cuesta unos 0,0045 USD por minuto de voz.
- Estimación aproximada: **una carrera de 30 minutos suele costar unos céntimos, rara vez más de 0,25 USD.** Depende de cuánto hables con el equipo.
- OpenRouter puede caducar el saldo no usado después de un año.

**ElevenLabs** (plan mensual o pago por uso)
- **Free:** 0 USD, unos 10.000 caracteres al mes. Sirve para probar, pero no para correr con regularidad, y no todas las voces se pueden usar en el plan gratuito.
- **Starter:** unos 6 USD al mes (el primer mes costaba 1 USD al escribir esto), unos 75.000 caracteres al mes. **Recomendado para empezar.**
- Hay planes mayores si corres mucho.
- Una sola vez, durante la configuración, RRCA prepara los mensajes estándar del equipo y los avisos de Sara. Eso usa una vez entre 15.000 y 25.000 caracteres aproximadamente.
- Después, una carrera típica usa entre 3.000 y 10.000 caracteres, según cuánto hables con el equipo y cuánto pase en la carrera.

**Consejos para controlar el gasto**
- Pon un **límite de gasto** en cada clave (se explica abajo).
- Empieza con poco, por ejemplo 10 USD en OpenRouter y el plan Starter en ElevenLabs.
- En RRCA, el ajuste **Máximo de consultas de IA por sesión** (por defecto 300) limita cuántas veces pueden Ben y Mik consultar a la IA en una sesión.
- Ambas webs muestran exactamente lo que has gastado.

Estas cifras son estimaciones, no una garantía. Tus costes reales aparecen en tus cuentas.

## 4. Crear tu clave de OpenRouter

1. Entra en [openrouter.ai](https://openrouter.ai) y pulsa **Sign in** (arriba a la derecha). Puedes entrar con una cuenta de Google o con tu correo electrónico.
2. Abre **Credits** ([openrouter.ai/settings/credits](https://openrouter.ai/settings/credits)) y pulsa **Add Credits**. Paga una cantidad pequeña, por ejemplo 10 USD, con tarjeta.
3. Abre **Keys** ([openrouter.ai/settings/keys](https://openrouter.ai/settings/keys)) y pulsa **Create Key**.
   - Nombre: por ejemplo `RRCA`.
   - **Credit limit:** escribe una cantidad, por ejemplo `5`. La clave deja de funcionar cuando se gasta esa cantidad.
4. Pulsa **Create**. La clave se muestra **una sola vez**. Empieza por `sk-or-`. Cópiala enseguida (selecciónala y pulsa Ctrl+C) y guárdala en un lugar seguro, por ejemplo en un gestor de contraseñas.

## 5. Crear tu clave de ElevenLabs

1. Entra en [elevenlabs.io](https://elevenlabs.io) y pulsa **Sign up**. Confirma tu correo electrónico.
2. Elige un plan en **Pricing** o en los ajustes de tu cuenta. **Starter** es la opción segura (ver costes arriba).
3. Elige voces: abre la **Voice Library** (a veces "Voices" → "Explore"). Filtra por tu idioma de radio (por ejemplo **Spanish**) y escucha algunas. Elige tres, una para Ben, otra para Mik y otra para Sara (para Sara va bien una voz femenina), y pulsa **Add to my voices** en cada una. Solo las voces de "My voices" aparecerán después en RRCA.
4. Crea la clave: en tu cuenta abre **API Keys** (normalmente en **Developers** o en el menú del perfil) y pulsa **Create API key**.
   - Nombre: por ejemplo `RRCA`.
   - Permisos: basta con **Text to Speech: Access** y **Voices: Read**. Todo lo demás puede quedar desactivado.
   - Si se ofrece, pon un **credit limit**.
5. Copia la clave (empieza por `sk_`). Normalmente también se muestra **una sola vez**.

## 6. Instalar RRCA

1. Descarga `RobertsCrewChiefAdvanced.zip` desde la [página de descarga](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest).
2. Clic derecho sobre el ZIP → **Extraer todo…** y elige una carpeta nueva, por ejemplo `C:\Simracing\RRCA`. No lo extraigas en una carpeta de Crew Chief existente.
3. En la carpeta nueva, haz doble clic en **CrewChiefV4.exe**. Si Windows muestra el aviso azul "Windows protegió su PC", pulsa **Más información** → **Ejecutar de todas formas**. Aparece porque el programa es nuevo y no está firmado.
4. Se abre la ventana de RRCA. La ventana clásica de Crew Chief queda minimizada detrás, en la barra de tareas; las dos forman parte del mismo programa.

**¿Ya usas Crew Chief?** No hay problema. RRCA tiene sus propios perfiles y sonidos y no modifica tu Crew Chief. No ejecutes los dos a la vez.

## 7. Configurar RRCA

Haz todo esto con el simulador cerrado o parado en boxes, nunca conduciendo.

**a) Elegir idiomas.** Arriba a la derecha, en **Idioma de la interfaz**, cambias la ventana entre Español, English y Deutsch. El idioma del equipo se ajusta aparte en **IA y radio** → **Idioma de la radio** (Automático usa el idioma de Windows). Si cambias el idioma de la radio más tarde, vuelve a pulsar **Preparar clips de radio** y **Generar paquete de Sara** (paso c) y reinicia RRCA.

**b) Introducir las claves.** Ve a **Equipo y voces** → **Servicios y claves**.
- Pega la clave de OpenRouter en el campo **OpenRouter (Ben, Mik, reconocimiento de voz)** (haz clic en el campo y pulsa Ctrl+V) y pulsa **Guardar**.
- Pega la clave de ElevenLabs en el campo **ElevenLabs (voces)** y pulsa **Guardar**.
- Pulsa **Probar conexión**. RRCA indica si la conexión funciona.

**c) Dar voz al equipo.** Sigue en **Equipo y voces**:
1. Pulsa **Cargar lista de voces**. Aparecen tus voces de "My voices" en ElevenLabs.
2. Elige una voz para Ben, Mik y Sara y escúchala con **Probar**.
3. Pulsa **Preparar clips de radio**. Crea una vez los mensajes estándar y tarda unos minutos.
4. Pulsa **Generar paquete de Sara** y espera a que termine.
5. **Cierra RRCA por completo y vuelve a abrirlo.** Los avisos de Sara solo funcionan después de este reinicio.

**d) Micrófono y botón de radio.**
1. En **Equipo y voces** → **Dispositivos y botón de radio**, elige tu micrófono.
2. Pulsa **Ventana de Crew Chief** para traer la ventana clásica al frente.
3. Allí, elige tu volante en la lista de controladores, marca la acción **"KI-Team anfunken"** (el nombre está en alemán: "llamar al equipo de IA") y pulsa **Assign**. Después pulsa el botón del volante que quieras usar. Si no ves la acción, pulsa antes **Add/Remove Actions**.
4. Vuelve a la ventana de RRCA. Puedes volver a minimizar la ventana clásica.

**e) Tu nombre.** En **IA y radio** → **Tu perfil de piloto**, escribe tu nombre y, si quieres, un nombre corto para la radio. Pulsa **Aplicar** abajo.

**f) Tu simulador.** En la página **Cockpit**, activa **Detectar simulador automáticamente**. RRCA pondrá en marcha el equipo cuando tu simulador esté abierto. También puedes elegir el simulador de la lista y pulsar **Iniciar**. En los ajustes del simulador tiene que estar activada la telemetría o la memoria compartida (shared memory); la documentación de Crew Chief lo explica para cada simulador.

**g) Informes por radio.** No hay cantidad de radio que ajustar; el equipo habla siempre según la carrera. En **IA y radio** → **Informes periódicos por radio** solo activas o desactivas temas. El ritmo lo pone el equipo: en carreras cortas de hasta 15 minutos cada tema técnico llega una o dos veces, en carreras más largas más a menudo. El coche de delante y el de detrás llegan más a menudo, el doble en un duelo cerrado. En fases tranquilas llegan neumáticos, daños, tiempo y temperatura de pista; en un duelo lo técnico espera. Eventos como daños, sanciones, amarillas o mejores vueltas llegan siempre al momento.

## 8. Tu primera prueba

1. Arranca el simulador y siéntate en el coche, en boxes.
2. RRCA debe mostrar el simulador como conectado y el equipo te saluda.
3. Mantén pulsado el botón de radio, haz una pregunta sencilla, por ejemplo *"¿Cuánto combustible tengo?"*, y suelta el botón.
4. Mik debería responder en pocos segundos.
5. Haz después una sesión corta de entrenamiento antes de tu primera carrera.

## 9. Problemas y soluciones

**El equipo no dice nada.**
Comprueba que RRCA muestra el simulador como conectado, que la telemetría está activada en el simulador y que **Probar conexión** funcionó con tus claves. Revisa tu saldo en OpenRouter y ElevenLabs.

**Sara no me avisa.**
Vuelve a pulsar **Generar paquete de Sara**, espera a que termine y reinicia RRCA. Un aviso rojo en la ventana explica qué falta.

**La lista de voces está vacía.**
Añade voces a **My voices** en ElevenLabs y pulsa de nuevo **Cargar lista de voces**. Comprueba que la clave tiene el permiso **Voices: Read**.

**No entiende mi pregunta.**
Mantén pulsado el botón un momento antes de hablar y suéltalo cuando hayas terminado. Habla en tu idioma de radio. Comprueba el micrófono elegido.

**De repente deja de hablar.**
Puede que se haya acabado tu saldo o tus caracteres del mes, o que se haya alcanzado el límite de la clave. Revisa las dos webs.

**Los comandos de voz clásicos de Crew Chief en inglés no funcionan.**
Estos comandos antiguos usan el reconocimiento de voz de Windows. Instala el inglés con reconocimiento de voz en Windows (Configuración → Hora e idioma → Idioma y región). Ben, Mik y Sara no lo necesitan.

## 10. Datos y privacidad

- Cuando hablas con el equipo, tu pregunta hablada, los datos de carrera necesarios y, si la memoria del piloto está activada, las notas relacionadas se envían a OpenRouter y al modelo de IA que use. El texto que se va a decir se envía a ElevenLabs. Se aplican las normas de cada proveedor: [privacidad de OpenRouter](https://openrouter.ai/privacy), [condiciones de ElevenLabs](https://elevenlabs.io/terms-of-use-eu).
- El micrófono solo graba mientras mantienes pulsado el botón de radio. No se guardan grabaciones completas.
- Al iniciarse, RRCA pregunta a GitHub si hay una versión nueva. No se envían datos personales.
- Tus claves se guardan cifradas para tu usuario de Windows (Windows DPAPI) y nunca se incluyen en la descarga.
- La opción **Enviar nombres de pilotos a la IA** está desactivada en los perfiles nuevos.
- La memoria del piloto guarda notas y preferencias solo en tu PC. No entrena ningún modelo de IA.

## 11. Actualizar, desinstalar e informar de errores

- **Actualizar:** cuando hay una versión nueva, RRCA muestra arriba un botón **Actualizar a …**. Púlsalo y confirma: RRCA descarga y comprueba la actualización, se reinicia y conserva tus claves, perfiles y memoria. También puedes descargar el ZIP nuevo y extraerlo encima de tu carpeta de RRCA con RRCA cerrado. Si has cambiado tus propias frases de radio en `Rennfunk.*.json`, guárdalas antes, porque la actualización sobrescribe estos archivos.
- **No** instales el instalador normal de Crew Chief ni sus actualizaciones sobre la carpeta de RRCA. Si tienes un Crew Chief normal, déjalo en su propia carpeta.
- **Desinstalar:** cierra RRCA y borra la carpeta de RRCA. Tus datos personales (ver la tabla de abajo) se quedan hasta que los borres tú.
- **Informar de un error:** abre un [issue en GitHub](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/issues) o escribe en el [hilo de virtualracing.org](https://forum.virtualracing.org/threads/rrca-erweiterung-freier-ki-boxenfunk-fuer-crew-chief-v4.146346/). Indica la versión (`VERSION.txt` en la carpeta de RRCA), el simulador, el circuito, la hora y lo que oíste. **Nunca publiques tus claves.** Por favor, no contactes al equipo de Crew Chief por temas de RRCA.

## 12. Detalles técnicos

### Dónde guarda RRCA los datos

"Documentos" es tu carpeta Documentos de Windows (puede estar redirigida a OneDrive). Cada carpeta se crea solo cuando se usa la función correspondiente.

| Qué | Dónde |
|---|---|
| Perfiles | `Documentos\RRCA\CrewChiefV4\Profiles` |
| Ajustes de controladores | `…\Profiles\ControllerData` |
| Registros | `Documentos\RRCA\CrewChiefV4\DebugLogs` |
| Registro de radio IA, si está activado | `Documentos\RRCA\CrewChiefV4\AiTeam\Logs` |
| Datos de ejecución y sonidos | `%LOCALAPPDATA%\RobertsCrewChiefAdvanced` y `…\Sounds` |
| Paquete de spotter de Sara | `…\Sounds\voice\spotter_Sara` |
| Ventana de RRCA (idioma, caché) | `%LOCALAPPDATA%\RCCA\WebView2` |
| Ajustes de .NET | `%LOCALAPPDATA%\Britton_IT_Ltd\…\user.config` |
| Claves | `%APPDATA%\RobertsCrewChiefAdvanced\api_key.bin` y `elevenlabs_key.bin` |
| Clips de voz preparados | `%APPDATA%\RobertsCrewChiefAdvanced\stimmen-cache` |
| Memoria del piloto, si está activada | `Documentos\RRCA\Fahrergedaechtnis` |
| Grabador de diagnóstico (activado por defecto, se puede desactivar) | `Documentos\CrewChief20\RCCA-LiveDiagnostics` |
| Resumen de costes (ElevenLabs, OpenRouter) | `Documentos\CrewChief20\RCCA-LiveDiagnostics\Verbrauch\verbrauch.csv` |

El grabador de diagnóstico está limitado a 128 MB por grabación y 512 MB en total. Nunca guarda claves ni grabaciones del micrófono, pero puede contener nombres y textos de radio; revísalo antes de compartirlo.

### Tus propias frases de radio

Las frases fijas de Ben y Mik están junto al EXE, un archivo por idioma de radio: `Rennfunk.de.json`, `Rennfunk.en.json` y `Rennfunk.es.json`. Puedes cambiar grupos sueltos con RRCA cerrado, de 1 a 16 versiones por grupo. Los marcadores como `{position}` o `{opponent}` deben quedarse. Si un archivo no es válido o pasa de 64 KB, se usan las frases integradas, y la prueba de radio en **Equipo y voces** → **Probar mensajes con el coche parado** lo indica. Una actualización sobrescribe estos archivos, así que guarda antes una copia de tus cambios.

### Compilarlo tú mismo

Con Visual Studio 2022 o las Build Tools:

```
msbuild CrewChiefV4/CrewChiefV4.csproj -restore -p:Configuration=Release
./build/package.ps1 -OutDir dist/RRCA -PublicDistribution
```

## 13. Licencia y agradecimientos

RRCA es una extensión no oficial basada en Crew Chief V4 de Britton IT Ltd y, como Crew Chief, se publica bajo la [licencia MIT](LICENSE). Muchas gracias al equipo de Crew Chief por esta base. RRCA no es un producto del equipo de Crew Chief ni cuenta con su soporte. Los paquetes de sonido de Crew Chief tienen sus propios derechos y no se incluyen. Otros componentes: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md), [NOTICES_ES.md](NOTICES_ES.md).

Un proyecto de Robert y Joshua Gerke.

## 14. Historial de versiones

Las novedades de versiones de prueba anteriores, las más recientes primero. Lo nuevo de Alpha 0.56 está al principio de esta página.

### Alpha 0.54: posiciones al instante, datos comprobados al hablar, menos radio

- **Las posiciones perdidas y ganadas siempre te llegan.** Un cambio de posición va ahora antes que los doblados, la técnica y los tiempos. Si no lo oíste porque Sara interrumpió o el mensaje caducó, vuelve a los cinco segundos con tu posición actual. En Mantorp y Daytona (21.12.) las posiciones perdidas llegaron hasta 40 s tarde o no llegaron, y en Mantorp (23.12.) «P9» se cortó a los 0,01 s.
- **Datos comprobados justo antes de hablar.** Los segundos hasta un doblado, las diferencias, las mejores vueltas y las comparaciones por sectores se miden de nuevo en el momento del aviso. Si ya has pasado al doblado, el aviso se omite. Un valor atípico en un sector («2,8 segundos en el sector 1») o una mejor vuelta que no encaja ya no se dice, y una vuelta anulada nunca cuenta como tu mejor vuelta.
- **Menos radio, tu duelo primero.** En las carreras del 21.12. el equipo habló entre el 37 y el 47 % del tiempo. Ahora hay un límite para los temas secundarios, los informes combinados son más cortos y en un duelo cerrado solo oyes diferencias. La distancia con el de delante y el de detrás ya no espera a una pausa en el duelo. Las paradas y los abandonos de la parrilla se mantienen, y las tres mayores velocidades punta llegan en una frase.
- **Más variedad.** Nuevas frases para temperaturas de neumáticos y frenos, daños, sectores, doblados, velocidad punta y el balance de media carrera, en alemán, inglés y español. «En tu clase» ya no acompaña a cada frase.
- **Última vuelta y meta.** «¡Última vuelta!» y «¡En meta!» vuelven una vez en versión corta si se cortaron. El aviso de meta y el balance de Ben ya no se repiten.
- **Una voz de reserva más natural.** Si se acaba tu saldo de ElevenLabs o el servicio no responde, el equipo habla primero con una voz de OpenRouter (medido: de 0,4 a 1,1 s hasta la frase completa) y solo después con la voz de Windows. Usa tu clave de OpenRouter y allí tiene un pequeño coste.

### Alpha 0.53.8: RaceRoom, AMS2 y LMU – el aviso de meta siempre llega, vueltas bien validadas, radio más tranquila

- **El aviso de meta y el balance siempre llegan.** En LMU Barcelona (20.12.) el final de la sesión borró el aviso de meta que ya estaba en cola y el equipo se quedó mudo. Ahora los mensajes del equipo sobreviven al final de la sesión y los descartados ya no bloquean el balance de Ben.
- **LMU valida bien las vueltas.** Una vuelta para la que LMU da un tiempo cuenta. Los avisos de límites de pista por sí solos ya no anulan una vuelta. Tu mejor vuelta 1:44,872 se dio como «no cuenta» y el balance contó 9 vueltas inválidas en vez de 6.
- **Menos radio de límites y combustible en LMU.** Mik avisa de los puntos de límites solo en cada punto entero y antes de la sanción, no en cada paso, y ya no dos veces. Si combustible y energía llegan a meta, oyes una frase corta en vez de una larga comparación.
- **Posiciones correctas en la salida.** Nada de «hemos caído» en los primeros 20 s tras la verde; la base es tu puesto en parrilla. El resultado de la clasificación en LMU espera a que la posición sea firme. El saludo da tu puesto de salida solo cuando es correcto tras el cambio de sesión (RaceRoom Watkins Glen: «puesto 20» en vez de 23).
- **Sin números falsos.** Sin duración de carrera tomada del reloj del garaje de LMU («carrera de 1 minutos»), sin diferencias mayores que un tiempo de vuelta («155 segundos delante»), pérdida por daños solo con vueltas que encajan.
- **Última vuelta a tiempo.** El aviso de última vuelta espera un momento en la línea al contador de la simulación en vez de llegar 65 s tarde (RaceRoom Red Bull Ring).
- **Menos repeticiones.** Las mejores vueltas absolutas de otras clases (LMP2 para un piloto de GT3) ya no salen por radio, ni las de clase en la vuelta de salida o por centésimas. Mik dice una vuelta anulada una sola vez. Nada de «tienes compañía» si el de atrás se está alejando, ni «se ha parado uno detrás» para un coche del que ya te avisaron delante.
- **Además desde Alpha 0.53:** la referencia de tu mejor vuelta (tiempo, combustible, tiempo atmosférico) llega en libres y clasificación junto con el saludo en boxes, si se acaba tu saldo de ElevenLabs el equipo sigue con la voz de Windows en tu idioma de radio, e iRacing nombra las paradas de los rivales.

### Alpha 0.53: Tiempo real en la radio – tu duelo primero, sin diferencias viejas, frases más rápidas

- **Tu duelo primero.** Posición ganada, posición perdida y presión desde atrás llegan ahora justo después de los peligros y de la última vuelta, antes del tiempo restante, las noticias del pelotón y los análisis. En las carreras del 2 al 7 de diciembre estos mensajes esperaban 5,7 s de media y a veces más de 20 s (AMS2: «Jesus Castro te ha pasado» llegó 26 s tarde).
- **Defender sin esperar.** El aviso de que alguien se acerca por detrás ya no espera a que baje la «tensión», porque la tensión es el propio duelo. Rueda con rueda, el equipo sigue callado. Las comparaciones por sectores y los análisis siguen siendo uno por vuelta, para que un duelo largo no se llene de charla.
- **Nunca más diferencias viejas.** Un informe de diferencias que espera más de 8 s se rehace con valores frescos antes de decirlo. Los demás mensajes de diferencias con más de 12 s se descartan. En LMU Paul Ricard, «1,3 segundos por detrás» aún se dijo 53 s después de medirlo.
- **Frases más rápidas.** Para cambios de posición y presión desde atrás, la redacción de la IA tiene como máximo 1,5 s y ya no piensa largo rato. Si no basta, sale al instante una frase fija entre muchas variantes.
- **Memoria de frases más grande.** Las frases fijas sin números de hasta unos 110 caracteres, por ejemplo los avisos de límites de pista, se guardan y solo cuestan créditos de ElevenLabs la primera vez. La memoria guarda 6000 frases. El aviso por debajo del 10 % de saldo se mantiene.
- **«¿Qué hora es?»** El equipo conoce ahora la hora de tu PC.

### Alpha 0.52: iRacing a punto para carrera – balance en meta, sanciones claras y resumen de costes

- **Balance en meta, no una vuelta antes.** En iRacing Le Mans (09.12.) Ben resumió la carrera en tu última vuelta, porque iRacing cuenta tarde la vuelta del líder en la bandera. Ahora un coche solo cuenta como llegado cuando cruza de verdad la línea, y los avisos de posición terminan cuando el líder ve la bandera.
- **Tu vuelta de clasificación cuenta.** En la Lone Qualify, el 1:31,666 limpio se quedó en «sin vuelta cronometrada». RRCA lee ahora el paso por meta de tu propia telemetría, el balance da tu tiempo y tras la última vuelta permitida no hay «una vuelta más».
- **Velocidad punta del velocímetro.** Los avisos y balances usan tu valor real del velocímetro (Suzuka ~236 km/h en vez de valores de 270). Los nombres con acentos salen bien y desaparece la cifra que iRacing añade a nombres repetidos («Matos3»).
- **Sanciones en una frase clara.** La sanción de slow-down llega con una instrucción breve en vez de una frase rota. Sin «sanción cumplida» en entrenamientos ni al cambiar de sesión.
- **Un saludo y menos reloj.** Solo un saludo por sesión. El tiempo restante llega como mucho cada unos tres minutos, en el aviso que sea.
- **Tu pregunta primero.** Mientras esperas una respuesta, los avisos tranquilos esperan. Las preguntas por el tiempo más rápido usan la tabla en vivo. Un aviso cortado no se repite si el mismo miembro del equipo ya ha seguido.
- **Resumen de costes.** RRCA cuenta caracteres y créditos de ElevenLabs y tokens y coste de OpenRouter por sesión. En Equipo y voces ves hoy, el mes y los caracteres que le quedan a tu plan de ElevenLabs hasta la renovación, con aviso por debajo del 10 %. Cada sesión queda en `Documentos\CrewChief20\RCCA-LiveDiagnostics\Verbrauch\verbrauch.csv`. Las frases fijas cortas sin números («¡Verde, verde, verde!», «Box, box») se guardan y solo cuestan créditos una vez.
- **Crew Chief 4.19.6 para iRacing temporada 2027 S1.** Circuitos nuevos y el nuevo Lamborghini GT3, el ajuste de telemetría renombrado (`irsdkLogAllCar`) y la velocidad oficial del pace car. El actualizador de Crew Chief ya no ofrece sustituir RRCA.
- **Diagnóstico activado por defecto.** El grabador local de diagnóstico arranca con RRCA para que cada carrera tenga su balance de radio. Si lo desactivas en RRCA, sigue desactivado. Los informes de telemetría también se escriben tras la carrera y dicen «desconocido» si iRacing no grabó los demás coches.
- **Idioma de radio «automático» sigue a Windows.** El equipo vuelve a hablar el idioma de tu Windows (alemán, inglés o español).

### Alpha 0.50: iRacing Focus – balance real de carrera, llevarlo a casa en el límite de incidentes e informe de telemetría

- **Balance real de la carrera al final.** En iRacing la clasificación y la carrera comparten el mismo identificador de sesión; por eso, tras la carrera de Suzuka (06.12.), el equipo repitió tres veces el balance de la clasificación. Ahora RRCA detecta la llegada a meta y Ben resume la carrera. El balance de la clasificación da el puesto correcto aunque la tabla de tiempos ya esté vacía.
- **Llevarlo a casa en vez de atacar.** Desde el 80 % del límite de incidentes, o si el de delante ya no se alcanza antes de la bandera, el equipo dice «a casa» en vez de «siguiente objetivo». El último aviso antes de la descalificación va primero, dice «descalificado» en vez de «te echan del servidor» y no se repite.
- **«¡Limitador puesto!» y «demasiado cerca».** Si el limitador de boxes está puesto en pista, Sara avisa al momento; si solo fue un toque, Mik te dice después dónde fue. Si en carrera sigues a menos de unos 10 m y llega una frenada, Sara dice «deja aire».
- **Daños con criterio.** Una reparación obligatoria ya no significa «no está para correr, a boxes». El diagnóstico se da una vez y ya no dentro del parte del tiempo, y la pérdida de tiempo solo cuenta vueltas limpias. Tras un contacto no hay elogio «sin contacto», y solo una valoración por maniobra.
- **Velocidad punta por vuelta con rebufo.** Al tercio y a los dos tercios de la carrera llega la comparación de velocidad punta, con tu valor sin rebufo y con rebufo. Si lo pides, compara vuelta a vuelta.
- **Informe de telemetría tras cada sesión de iRacing.** Con el archivo .ibt, RRCA escribe un informe en Documentos\RRCA\Telemetrie-Auswertung: tiempos por vuelta, sectores, vuelta ideal, velocidad punta con indicador de rebufo, incidentes con lugar y distancia al de delante, limitador en pista. iRacing tiene que grabar la telemetría.
- **Correcciones menores.** Sin consejos de control de tracción para coches sin TC, sin avisos de banderas ni de boxes tras la bandera a cuadros, sin falso salto de temperatura al cambiar de sesión, veredicto de salida solo con el balance neto.

### Alpha 0.49: sin coches fantasma en la meta

- **Ningún «coche parado» en la línea de meta.** Los pilotos que están en el garaje, fueron remolcados o perdieron la conexión ya no tienen posición en pista para el equipo. En iRacing Road America (06.12.) dos pilotos que nunca salieron estaban para el equipo sobre la línea de meta, y Sara decía en cada vuelta «el coche parado sigue ahí». Vale en todos los simuladores: los puestos del garaje (RaceRoom), el pit lane, el box y un safety car o pace car aparcado nunca son un peligro. Los incidentes reales hasta 200 m por delante se siguen anunciando.
- **Puesto correcto en el balance de la clasificación.** Si los tiempos ya estaban borrados al cargar la carrera, el equipo decía «puesto 1» aunque eras octavo. Ahora dice el puesto del simulador o solo tu tiempo.
- **Pilotos que no salieron, con nombre.** Si un piloto se queda en el garaje, Ben dice poco después de la salida quién falta y cuántos coches hay de verdad en carrera.
- **Combustible en sprints sin listas de cifras.** Si el depósito da para más del doble hasta meta, el equipo solo dice que el combustible no es problema, en vez de «da para 78 vueltas» en una carrera de 15 minutos. Si no, da la autonomía en vueltas enteras.

### Alpha 0.48: doblajes, sanciones y daños bien anunciados

- **Aviso antes de que te doblen.** Cuando un coche de tu clase con una vuelta de ventaja llega por detrás, Sara lo dice unos segundos antes de la bandera azul, con nombre y distancia. Si es el líder, lo dice tal cual. También funciona con «spotter off», y la bandera azul de después no lo repite. Petición de Rob tras la carrera de LMU en Paul Ricard (05.12.).
- **Sin «última vuelta» falsa en carreras por tiempo.** Si el líder llega a la línea justo antes o después de que acabe el reloj, no está claro si queda otra vuelta. Entonces el equipo no anuncia la última vuelta. Tras la bandera a cuadros del líder, tu vuelta actual es la última. El ritmo para la proyección sale de vueltas limpias, no de vueltas de boxes.
- **Ningún daño que siga tras la reparación.** En LMU el equipo seguía diciendo «aerodinámica muy dañada» tras la parada porque el juego guarda el mayor impacto de la sesión. Sin abolladuras ni piezas sueltas, la carrocería cuenta ahora como intacta. El mismo daño se repite como mucho cada 5 minutos, y los informes rutinarios ya no añaden consejo de boxes.
- **Sanciones sin duplicados.** Si la sanción llega primero sin tipo y dirección de carrera la nombra segundos después, el equipo solo dice la que tiene tipo. «Sanción pendiente» ya no llega justo después de cumplirla. Un drive-through no recibe ánimos de reparación ni cuenta como parada en el balance.
- **Tono adecuado al ganar puestos.** Si subes porque el de delante entra a boxes, Ben no elogia un adelantamiento. «Puesto recuperado» solo llega mientras sigues manteniendo el puesto.
- **Nombres iguales en todas partes.** Los avisos del pelotón y el balance final limpian los nombres de los pilotos igual que el resto de la radio.

### Alpha 0.47: Calma en la salida

- **Todo lo importante antes de la salida.** Antes de la carrera Ben saluda en corto y dice lo que cuenta: circuito y distancia («carrera de 15 minutos» o «a 12 vueltas»), puesto de salida, tiempo y la estrategia de combustible de libres y clasificación («Combustible según los libres: llega a meta»). Sin datos de libres no dice nada de estrategia en vez de adivinar. En la vuelta de formación solo hay un aviso.
- **En verde solo un grito corto de salida.** «¡Verde, vamos!», «¡Verde, verde, verde!», «¡Vamos, vamos, vamos!» y tres más, también en alemán e inglés. Sin nombre y sin consejo. Si el saludo sigue sonando, el grito de salida lo corta. Si no puede sonar en los 4 s tras el verde, se descarta. El verde lo detecta Crew Chief; el equipo dice su grito, nunca los dos a la vez. Si dejas la voz propia de Crew Chief, solo Crew Chief dice verde.
- **Calma tras la salida.** Hasta que el pelotón se ordena solo hablan el spotter, los peligros por delante, las banderas, los daños y los avisos importantes. Un accidente detrás de ti y la proyección de combustible esperan a que acabe la fase de salida. En RaceRoom Silverstone el aviso de combustible llegó 11 s tras el verde, calculado con unos cientos de metros.
- **Balance de radio de toda la carrera.** Si el simulador aún indicaba «terminada» de la sesión anterior al cargar, 0.46 escribía el informe poco después de la salida. Ahora la meta solo cuenta tras una fase en verde.
- **Libres sin avisos falsos.** Ya no hay balance de libres al subir al coche antes de rodar (iRacing indicaba 0 de tiempo restante). Una parada larga en boxes durante los libres, por reparación o reglajes, ya no se anuncia como parada medida.

### Alpha 0.46: Sara solo mira hacia delante

- **Peligros solo hasta 200 m por delante, en todos los simuladores.** Sara avisa de trompos y coches parados o lentos en cuanto están a 200 m o menos delante de ti. Ya no avisa de lo que pasa detrás, tampoco del tráfico rápido que llega por detrás. Es la decisión de Rob tras las carreras de prueba.
- **Vuelven los coches lentos, pero solo los de verdad.** Un coche es lento si durante 1,5 s va por debajo de la mitad de la velocidad que lleva el pelotón en ese mismo punto, o si el propio Crew Chief lo da por detenido. Frenar antes de una curva no es un peligro. Reproducido con carreras reales: en Imola (30.11.) no queda ninguno de 20 falsos avisos de «coche lento», en Buenos Aires (04.12.) los avisos de accidente llegan antes que en 0.45.
- **El pit lane y las paradas nunca son un peligro.** Sara no avisa de coches con estado de boxes ni dentro de la zona de boxes, que RRCA aprende solo en cada sesión, tampoco cuando pasas junto al pit lane.
- **El peligro va antes que los datos, también en clasificación.** Un coche parado delante ya no queda detrás del informe de Mik o de Ben.
- **Ninguna distancia dos veces.** Si el equipo acaba de decir una distancia, no la repite durante 20 s.
- **Mejores vueltas agrupadas.** Una nueva vuelta rápida del mismo rival solo se avisa si es al menos 0,3 s más rápida que la última avisada.
- **Los avisos técnicos esperan como mucho 10 s.** Neumáticos demasiado calientes, suciedad en los neumáticos, plano y motor llegan tras 10 s también en un duelo, pero nunca rueda con rueda ni en curvas o zonas de frenada.
- **Salidas de pista también en AMS2.** Si el simulador no da la superficie, RRCA detecta tres ruedas fuera de la pista a partir de la dinámica del coche.
- **Final de carrera y resumen.** Sin «última vuelta» en carreras por tiempo mientras el reloj aún permita otra vuelta. Tu posición final cuenta desde tu propia línea de meta y el resumen la usa. Si pierdes tres o más posiciones en la salida, el equipo lo dice también en la fase de salida.
- **El modo de spotter realista nunca silencia a Sara.** Solo cambia el estilo: «izquierda», «derecha», «libre» cortos.
- **Vigilancia de curvas y edad de neumáticos de los rivales.** El equipo puede avisarte una vez al llegar a la curva que elijas y sabe cuántas vueltas llevan los neumáticos de un rival desde su parada. En AMS2 tu número de paradas ya no vuelve a 0. Gracias a flaviorodrigo.
- **Balance de radio tras cada carrera.** Con el grabador de diagnóstico activado, 3 minutos después de la meta se guarda un informe en `RCCA-LiveDiagnostics\Funkbilanz`: qué dijo cada voz, qué calló cada regla y qué señales da el simulador, por ejemplo «consumo de combustible desactivado en el juego».

### Alpha 0.44: Paquetes limpios en los tres idiomas

- **Tus propias frases de radio en cada idioma.** Junto al EXE están ahora `Rennfunk.de.json`, `Rennfunk.en.json` y `Rennfunk.es.json`. Hasta ahora faltaban en el paquete los archivos en inglés y en español, y la aplicación remitía al alemán. Si un archivo no es válido, la prueba de radio lo indica ahora para cada idioma de radio y se usan las frases integradas.
- **Comparación por curvas con los rivales.** Si preguntas por un rival, el equipo sabe en qué curva eres más rápido o más lento, con el tiempo en curva y la velocidad de entrada y salida. Gracias a flaviorodrigo.
- **Guías actualizadas.** Los PDF ilustrados en alemán, inglés y español llevan la versión y la fecha de 0.44 y tienen una página nueva «Novedades desde Alpha 0.32». Hasta ahora seguían diciendo Alpha 0.32.
- **Assetto Corsa EVO sin restos.** RRCA lee AC EVO directamente a través de su memoria compartida. La app de Python de Assetto Corsa 1 incluida nunca se usaba y se ha eliminado. El instalador de plugins antiguo tampoco escribe ya nada en la carpeta de AC EVO.

### Alpha 0.43: Solo lo comprobado sale por radio

- **Sara solo avisa de peligros confirmados.** Un coche parado o casi parado durante varios datos frescos, uno que el propio Crew Chief da por detenido, o un trompo. Ir algo más lento ya no es un peligro; de ahí venían los falsos avisos de «coche lento». La amarilla solo nombra a un piloto que es él mismo un peligro.
- **«Spotter desactivado» solo apaga izquierda, derecha y libre.** Tráfico, peligros hasta 200 m, amarillas, safety car y todos los avisos de carrera siguen. La confirmación de Sara ahora lo dice.
- **Combustible y tiempo al inicio.** Antes de la primera vuelta de carrera, un cálculo fijo usa el tiempo de clasificación del mismo circuito y coche, lo dice y comprueba que la cantidad cabe en el depósito.
- **La última vuelta se oye.** La radio recuerda qué se reprodujo, se cortó o se descartó. Solo un peligro real puede cortar «última vuelta», y entonces vuelve enseguida en versión corta.
- **Mejor vuelta ya en la primera vuelta lanzada.** Si la primera vuelta contada de la carrera ya es la más rápida de la clase, Mik lo dice.
- **El resumen de carrera siempre llega.** Tras la meta ya no espera un momento tranquilo y lo reintenta si se pierde. Si pides el resumen, Ben lo repite al momento.
- **Sin comparación de ritmo con una vuelta de accidente.** La media frente a un rival solo cuenta tres vueltas regulares y no se repite con las mismas vueltas.
- **Neumáticos solo con medición.** Cada aviso de neumáticos dice si el dato es actual o antiguo. Ya no hay «sobrecalentado» con datos viejos.
- **AMS2: la salida de boxes no es una vuelta.** Si el box está justo antes de la línea, salir ya no inicia una vuelta cronometrada.
- **Empujón final solo en el último tercio**, sin elogios tras perder una posición, y un piloto más rápido que dejó la sesión aparece en los tiempos. La respuesta de posición de salida y el informe de estado usan la misma fuente.

### Alpha 0.42 «Funkfeuer»: la gran actualización de idiomas

- **Mucha más variedad, en los tres idiomas.** Unas 700 formulaciones nuevas por idioma, más de 2.000 frases nuevas en total. Cada aviso tiene ahora de 6 a 8 versiones, los frecuentes 8. Se detecta exactamente lo que Crew Chief ya detectaba, solo cambian las palabras.
- **Azar con memoria.** El equipo elige cada versión al azar y evita las que se oyeron hace poco. Antes muchos avisos seguían un orden fijo. Las cifras actualizadas justo antes de hablar no cambian la versión elegida.
- **Las banderas de Sara.** Cada bandera tiene ocho versiones cortas, la amarilla sigue en tres palabras como máximo. Las frases más repetidas en los registros del 13 al 28 de noviembre (amarilla, fin de amarilla, accidente delante, tiempo restante) ya no se repiten palabra por palabra.
- **Podio en aumento.** El tercer puesto tiene sus propias frases de alegría, el segundo más emoción y la victoria la alegría completa con doce versiones. Además, frases nuevas para la victoria de clase, la remontada y la bandera a cuadros.
- **Salida y saludo.** Diez frases de salida, ocho para la formación, ocho frases de ánimo en el saludo para libres, clasificación y carrera, y ocho introducciones en el briefing del menú.
- **Balance de carrera y resumen intermedio.** El balance tras la carrera tiene ocho introducciones, ocho historias de duelos y adelantamientos y ocho cierres para carreras buenas y para carreras difíciles. El resumen intermedio tiene ocho cierres por estado de ánimo y más frases sobre distancias.
- **Rutina y avisos.** Tiempo restante, vueltas, última vuelta, tiempo, ritmo, posición, stint, límite de boxes, trompos, coches lentos, tráfico por detrás, doblados, puntos de incidente, sanciones, daños, estrategia y sistemas del coche tienen de 6 a 8 versiones.

### Alpha 0.41: iRacing en el centro, Sara en tiempo real hasta 200 metros

- **Sara avisa de peligros hasta 200 m delante y detrás, pero al instante.** Trompos, coches parados y lentos llegan al momento, casi siempre en menos de un segundo, también detrás de ti. El aviso lejano hasta 1000 m desaparece. Sara mide «lento» con la velocidad habitual en ese punto exacto; un grupo que frena a la vez ya no es un trompo. En iRacing cuenta además el aviso «fuera de pista». Un coche calado en la salida se avisa 2 s después de arrancar.
- **Daños de iRacing en detalle.** iRacing no da valores por pieza, así que Mik dice reparación obligatoria u opcional, la fuerza del golpe en g y si fue contra el muro o un coche. En boxes da el tiempo de reparación y las reparaciones rápidas que quedan. Tras un golpe mide cuánto pierdes por vuelta y dice si la reparación compensa hasta el final. Si te falta velocidad punta, también lo dice. Antes, tras la bandera verde no se informaba de ningún daño.
- **Neumáticos en iRacing.** iRacing solo mide los neumáticos al parar en boxes. Justo entonces Mik da su estado: media delante y detrás, el reparto interior/centro/exterior llamativo con su lectura (presión, caída) y el neumático más gastado. Si preguntas después, el equipo da esos valores como «de la última parada», nunca como actuales.
- **Paradas en iRacing.** Al entrar en boxes Mik confirma el servicio elegido (neumáticos, litros, reparación rápida). Si paras mal, dice «demasiado adelante» o similar.
- **Puntos de incidente y avisos por tercios.** Con límite, avisos a un tercio, dos tercios y justo antes de la sanción: «Rob, ya no te puedes permitir mucho…». Sin límite, una indicación tras cada tercio de la carrera, también por límites de pista, pero solo si hubo algo nuevo.
- **El limitador de boxes solo al salir.** No al conectarte ni mientras estás parado en el box.
- **Menos repeticiones.** Saludo una vez, bandera de daños y negra una vez, un trompo una vez, solo el mejor tiempo rival más reciente. Ben ya no repite los puntos de incidente de Mik. Tras una descalificación solo el aviso y el resumen.
- **Cifras correctas.**
  - Posición y diferencia en tu clase, también en multiclase.
  - Se acabó «P1000» y los «1000 coches».
  - Posición de clasificación solo con la tabla completa.
  - Una primera vuelta con incidente no sirve de referencia.
  - Temperatura de pista solo medida, y nombres de circuito sin añadidos.
  - Las vueltas anuladas cuentan en el resumen.
- **Combustible.** El consumo de entrenamientos y clasificación es el valor inicial de la carrera. La proyección empieza tras media vuelta y repostar en el garaje ya no cuenta como consumo.
- **Diagnóstico.** La grabación sigue tras 128 MB. Los avisos descartados aparecen en el registro de conversación, y cada aviso de peligro indica desde cuándo el coche resultaba sospechoso.

### Alpha 0.40: Sara también arranca en inglés y español

- **La voz de Sara en EN y ES.** Con la radio en inglés o español, RRCA se quedaba en «la voz elegida de Sara está preparada pero no cargada», incluso tras reiniciar. La comprobación de inicio ahora conoce el idioma del paquete de Sara. Gracias a kamil-malinski por el aviso y la solución.

### Alpha 0.39: correcciones tras la carrera de RaceRoom en Hockenheim

- **Tu mejor vuelta como referencia.** Al salir a pista en libres o clasificación, Ben te dice tu mejor tiempo absoluto con este coche en este circuito, con la gasolina a bordo y la temperatura de pista y de aire: «Rob, tu mejor tiempo absoluto en esta pista hasta ahora es un … Esa es tu referencia.» Cuatro formulaciones alternas. Si estás hablando por radio, el aviso espera hasta dos minutos; si no, llega la próxima vez que salgas.
- **Base de datos de mejores vueltas para RaceRoom.** RaceRoom no informa del nombre del coche, así que la base de datos quedaba vacía. Ahora el modelo de coche del simulador sirve de clave.
- **Posición de salida correcta.** Cuenta el puesto en la parrilla, no el primer valor al crear la sesión. Desaparece «dos puestos perdidos desde la salida» con la posición sin cambios.
- **Ben no cambia el sentido.** Un aviso formulado libremente no puede invertir la dirección («se aleja» en vez de «se acerca»), inventar una causa (como un pinchazo), celebrar cuando pierdes un puesto ni afirmar «eres más rápido» sin pruebas. Si no, se usa la frase fija.
- **Comparación correcta en libres.** Ben compara las mejores vueltas de los demás con tu mejor vuelta de hoy, también la del hotlap anterior.
- **La defensa por detrás llega.** «… se acerca» espera más a que la radio esté libre y tiene más prioridad. Al hablar se comprueba si la distancia sigue siendo válida.
- **Llega la primera comparación de velocidad punta.** Si caduca sin oírse, se vuelve a preparar con valores frescos.
- **Se acabó el «te dejará sitio»** con tráfico de otra clase: eso nadie lo sabe de antemano.

### Alpha 0.38: correcciones tras la carrera de LMU en Algarve

- **Sara tiene prioridad.** Banderas amarillas, accidentes y coches parados o lentos interrumpen a Ben y a Mik al momento. Una respuesta a tu pregunta solo la interrumpe ante un peligro real.
- **Dos niveles para todos los avisos.** Los importantes llegan al momento, el resto espera su turno y llega en cuanto la radio queda libre. El tiempo de espera tras la radio en curso no cuenta como antigüedad, y un aviso solo se descarta si su contenido está realmente desfasado.
- **Amarilla con nombres**: «Amarilla, hay un accidente delante», «Amarilla, hay un coche parado delante» o «Amarilla, hay un coche lento delante», siempre con el nombre del piloto. Sara ya no avisa de contactos de otros pilotos sin consecuencias.
- **Abandonos**: Sara también los avisa con bandera amarilla.
- **Mejores sectores en carrera**: Ben los compara con el sector de la vuelta más rápida de tu clase, con el nombre. Las mejoras imposibles de la vuelta de salida se descartan.
- **La velocidad punta llega de verdad dos veces.** Si el aviso se pierde, vuelve más tarde. Solo se nombran coches que siguen en pista y tienen nombre.
- **El gran resumen de Ben**: una vez en carreras de hasta 30 minutos, dos veces hasta 60 minutos y tres veces en carreras más largas.
- **Los duelos siguen siendo lo principal**: el coche de delante, el de detrás, la diferencia con el líder y las comparaciones de mejores vueltas llegan como antes.

### Alpha 0.37: mejores vueltas, velocidad punta y tareas claras

- **Se anuncia cada mejor vuelta de la parrilla**, con el nombre y la diferencia con tu mejor vuelta, en entrenamientos, clasificación y carrera, también en la vuelta de salida y en la última vuelta. El aviso espera a que haya hueco y solo caduca cuando alguien ha sido más rápido. Si en carrera aún no tienes una vuelta válida, Ben compara con tu mejor vuelta de hoy o con tu última vuelta.
- **Velocidad punta dos veces por carrera**: en el primer tercio y en el último cuarto Ben nombra a los tres más rápidos en recta y tu valor con tu puesto.
- **Tu mejor vuelta cuenta si el simulador la cuenta.** Si RaceRoom toma como mejor vuelta una que Crew Chief marca como no válida, el aviso llega igualmente.
- **Ben responde a todo lo general**: situación de carrera, diferencias, tiempo restante, mejores vueltas, estrategia. Mik solo anuncia combustible, consumo, neumáticos, técnica y daños, breve y sin discutir.
- **Combustible en entrenamientos al momento**: una primera estimación tras unos cientos de metros y luego el consumo de la primera vuelta completa, aunque la vuelta se haya anulado. Si preguntas por el combustible para una duración de carrera, el equipo hace la cuenta en litros.
- **Mejores sectores en entrenamientos y clasificación** llegan al momento y breves; con tu vuelta más rápida hay un breve elogio.
- **Dirección de carrera en todos los simuladores**: Ben comenta advertencias y sanciones con sus propias palabras y con nombres.
- **Doblados**: solo se avisan cuando de verdad te acercas, no con una distancia constante.
- **Antes de la salida** el equipo ya no cree que la carrera ha terminado, y da el tiempo restante como valor actual.

### Alpha 0.36: correcciones

- **Clase correcta en carreras multiclase** (LMU, AMS2, iRacing). El resumen de carrera nombra al ganador de tu clase en lugar del ganador absoluto. La posición de clase y la velocidad punta de la clase son correctas.
- **FCY e interrupción en LMU.** Con FCY o bandera roja ya no cuenta medio pelotón como «lento» o «parado».
- **Combustible con su origen.** Si preguntas cuánto combustible necesitas para una distancia sin dar una cifra, el equipo dice de dónde sale el consumo: medido, proyectado o estimado de entrenamientos y clasificación. Solo tu propia cifra se llama «tu valor».
- **Ben no cambia cifras.** Una frase libre en un duelo ya no puede convertir «12 segundos» en «2 segundos».
- **No se pierde ningún nombre.** Si el aviso conjunto de Sara sobre paradas o abandonos no llega, los nombres vuelven a sonar. Con muchísimos avisos se descarta primero el menos importante, nunca un abandono.
- **Diagnóstico.** El tiempo de respuesta a tus preguntas mide solo la respuesta, no otro aviso intermedio.

### Alpha 0.35: el equipo habla según la situación

- **Sin niveles de radio.** Ben, Mik y Sara deciden cuándo llega cada información: los eventos al momento, el coche de delante y el de detrás más a menudo, lo técnico cuando hay hueco.
- **Spotter por radio.** «Spotter activado» y «spotter apagado» funcionan al momento y duran hasta reiniciar, también al pasar de la clasificación a la carrera.
- **No se pierde nada.** Un mensaje que nunca oíste no cuenta como dicho y llega en el siguiente intento. Neumáticos y estado del coche ya no desaparecen con un informe descartado.
- **Mejores sectores en carrera**, también en pleno duelo.
- **Avisos más honestos.** «Se acerca» solo cuando el de detrás de verdad se acerca; «la has recuperado» solo tras perder de verdad la posición. En carrera una vuelta más rápida es tu «mejor vuelta de carrera», y la vuelta de salida ya no sirve de referencia.
- **Primero las vueltas.** «Quedan dos vueltas» y «última vuelta» llegan antes del tiempo de vuelta.
- **Mik toma notas cuando se lo pides** («apúntalo»).
- **Estable.** Parar y reiniciar rápido entre clasificación y carrera ya no hace caer Crew Chief, y el modo del spotter se guarda.

### Alpha 0.32: el equipo vive la carrera

Ben comenta adelantamientos y duelos con emoción y con la historia del duelo, cada vez distinto (si la frase de la IA no llega en 2,5 segundos, usa la frase fija). Sara avisa de paradas, abandonos y descalificaciones de toda la parrilla, varias en una frase, y de trompos y accidentes detrás de ti. En carreras por tiempo Ben avisa a 15, 10, 5 y 2 minutos del final con tu posición. Tras la bandera Mik también nombra tus paradas.
