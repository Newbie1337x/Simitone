# Simitone Android port: hallazgos clave

Notas de la depuración del port a Android (MonoGame 3.8.4 oficial, GLES 3.x, rama `android-port`). Cada punto dice **síntoma → causa → solución aplicada → alternativas** para poder revisarlo si aparece una opción mejor.

Pruebas hechas en un Xiaomi 24069PC21G (Adreno, pantalla 2712×1220, Android con MIUI).

## 0. Cómo depurar (leer primero)

- **Siempre probar con `EmbedAssembliesIntoApk=true`** (ya está en `Simitone.Android.csproj`). Con *Fast Deployment* (Debug por defecto) los ensamblados quedan en `/data/data/com.simitone.android/files/.__override__/` y **tapan los del APK**: durante horas se probó código del 29 de julio sin saberlo. Si algo "no cambia", revisar esa carpeta (`adb shell run-as com.simitone.android ls files/.__override__`).
- **Medir rendimiento solo con Release.** Debug va muchísimo más lento (JIT sin optimizar). Comando que funciona (el AOT por perfil falla con `Common.Logging`):
  ```
  dotnet build -c Release -p:AndroidEnableProfiledAot=false -p:RunAOTCompilation=false -p:PublishTrimmed=false -p:AndroidLinkMode=None
  ```
  No activar trimming: FSO usa reflexión (`Activator.CreateInstance` de chunks IFF).
- **Logs:** `simantics_log.txt` y `crash.txt` en `/sdcard/Simitone/` pueden no escribirse tras reinstalar (la app cambia de uid y no puede escribir en archivos del uid anterior). Por eso las excepciones también van a logcat (`Console.WriteLine` aparece con el tag `DOTNET`): `SIMANTICS_EXC`, `GAME_CRASH_*`, `TS1_STACK_DROPPED`, `FPS`, `UI_SCALE`.
  ```
  adb logcat -d -v time | findstr DOTNET
  ```
- La app entra sola al vecindario; el botón de familia (arriba a la izquierda) abre el lote. `adb shell input tap 132 125` lo hace. Útil para pruebas automáticas con capturas (`adb shell screencap -p`).
- `/sdcard/Simitone/lightmode.txt` con un número 0–3 fuerza el modo de iluminación sin recompilar (ayuda de depuración en `MainActivity`).
- Compilar shaders `.fx` a `.xnb` para Android con la herramienta local (reproduce los `.xnb` originales byte a byte):
  ```
  cd FreeSO/TSOClient/tso.content
  dotnet tool restore
  dotnet mgcb /platform:Android /profile:Reach /compress:False /importer:EffectImporter /processor:EffectProcessor ^
     /outputDir:<salida> /intermediateDir:<obj> /workingDir:ContentSrc/Effects /build:2DWorldBatchiOS.fx
  ```
  El resultado va a `Content/Android/Effects/`. **Importante:** `/profile:Reach`; con `HiDef` cambia un byte de cabecera.

## 1. Mundo 2D: ruido, suelos/terreno ausentes, colores rotos

- **Síntoma:** pisos y terreno no se dibujan (queda el color de limpieza marrón), paredes con ruido por píxel, tinte raro.
- **Causa:** con `SoftwareDepth=true` (necesario en Android porque MonoGame/ES 1.00 no permite escribir `gl_FragDepth`) el motor dibuja el color marcando un **stencil** y después dibuja la profundidad en **otro render target**, exigiendo ese mismo stencil (`PPXDepthEngine.RenderPPXDepth`). Ambos RT deben compartir el mismo depth/stencil. El fork FSOMonoGame tenía `RenderTarget2D.InheritDepthStencil` (la llamada sigue comentada en `PPXDepthEngine`); MonoGame 3.8.4 oficial no lo tiene, así que la prueba de stencil siempre fallaba y la profundidad nunca se escribía.
- **Solución:** `PPXDepthEngine.InheritDepthStencil` replica la función por reflexión sobre la interfaz interna `IRenderTarget` (`GLDepthBuffer`/`GLStencilBuffer`) de MonoGame 3.8.4. Se llama en `SetPPXTarget` antes del primer uso del framebuffer.
- **Descartado:** precisión `mediump` en los pixel shaders (se probó cambiar a `highp` en los `.xnb` y no era la causa; los pixel shaders compilados traen `precision mediump float` y sigue siendo un riesgo teórico para `packDepth` en GPU que traten mediump como fp16).
- **Alternativas:** usar MRT con profundidad por hardware requeriría `gl_FragDepth` (ES 3.0 lo soporta, pero el GLSL que genera MojoShader es ES 1.00 sin la extensión). Otra opción es compilar MonoGame desde el fork del repo (`FreeSO/Other/libs/FSOMonoGame`) en vez del NuGet.

### 1b. Sims dibujados por encima de las paredes (z-buffer de los avatares)

- **Síntoma:** un Sim que pasa por detrás de una pared se veía por encima.
- **Causa:** en modo `SoftwareDepth` los sprites 2D no escriben el z-buffer de hardware (su profundidad va empaquetada en `BackbufferDepth`). El shader Vitaboy ya sabía comparar contra ese buffer (`SoftwareDepth` + `depthMap` + `depthOutMode`, ramas `#if SIMPLE`), pero `AvatarComponent.DrawAvatarMesh` dibujaba directo, sin `PPXDepthEngine.RenderPPXDepth`, y nadie activaba el parámetro `SoftwareDepth` del shader: el test quedaba apagado y el avatar tampoco escribía su profundidad.
- **Solución:** en modo software, `DrawAvatarMesh` fija `SoftwareDepth=true` en el efecto y dibuja dentro de `RenderPPXDepth(effect, forceDepth: true, ...)` (igual que terreno, techos y sprites). Verificado por el usuario en el teléfono.
- **Ojo:** cualquier otro objeto 3D dibujado con shaders `*iOS` fuera de `RenderPPXDepth` tendría el mismo problema (no hay otros en el modo 2D actual; con `Enable3D=true` habría que revisarlo).

## 2. Excepciones de SimAntics al entrar al lote (lámparas, teléfono, mostrador…)

- **Síntoma:** ráfaga de `NullReferenceException` / `IndexOutOfRange` en `VMThread.Pop` ("CT - Get my Room Impact in Temp 0").
- **Causa directa:** el lote guardado (`VMTS1ActivatorNew.ConvertThread`) restaura **stacks de hilos en pleno `main`** que apuntan a BHAV (4109, 4113, …) que **no existen** en ningún IFF presente en el teléfono (verificado leyendo `Objects.far`: `Lamps.iff` solo tiene 4096, 4116–4119, 4128–4131). Los frames quedaban con `Routine == null`.
- **Solución aplicada (mitigación, no causa raíz):** si algún frame no se resuelve, se descarta el stack de ese objeto (reinicia normalmente). Registra `TS1_STACK_DROPPED`.
- **Pendiente:** no se entendió por qué en PC no ocurre. Hipótesis sin comprobar: el lote en PC se carga distinto (p. ej. por un chunk `FSOV` o una copia/versión distinta de los datos), o el guardado viene de otra versión de los objetos. Sería bueno comparar los `Objects.far` de PC y teléfono y el lote cargado.
- **Descartado:** orden de enumeración de archivos (se ordena igual por seguridad en `Content._ScanFiles`), GUID duplicados (no hay), lecturas parciales de stream (`BinaryReader.ReadBytes` ya itera).

## 3. Toque desplazado y UI en un cuadrado pequeño

- **Síntoma:** la UI/arrastre solo funcionaba en un cuadrado arriba a la izquierda (1024×768) y los toques caían unas sillas a la izquierda.
- **Causa 1 (UI):** `GraphicsWidth/Height` quedaban en 1024×768 y `DPIScaleFactor` en 1; nadie lo ajustaba (FSODroid sí lo hacía). **Solución:** `SimitoneGame.Initialize` calcula `DPIScaleFactor = viewportHeight / MobileLogicalHeight (600)` en dispositivos con `SoftwareKeyboard`.
- **Causa 2 (toque):** MIUI aplicaba *letterbox* a la actividad (ventana 2329 px de ancho): lo dibujado y las coordenadas de toque tenían orígenes distintos (≈253 px de diferencia, medido con `adb input tap`). **Solución:** `MainActivity` pide pantalla completa inmersiva, `LayoutInDisplayCutoutMode.ShortEdges`, `MaxAspectRatio=4` y `ResizeableActivity=true`; ahora la superficie es 2712×1220 y los toques coinciden exactamente.

## 4. Iluminación: rojo en atardecer/amanecer y modo avanzado "transparente"

- **Datos:** `TimeOfDayConfig.ColorFromTime` define el color de la hora y le aplica `PowColor(..., 2.2)`: el naranja `(217,109,50)` del amanecer/atardecer pasa a ~`(0.70, 0.16, 0.03)` en "espacio lineal". El shader de escritorio lo multiplica con `gammaMulSimple`/`gammaMul` (`LightingCommon.fx`), que convierte a lineal, multiplica y vuelve a sRGB. El shader iOS (que Android carga porque `UseMRT=false`) multiplicaba directo (`pixel *= ambient`), con lo que el atardecer se veía rojo saturado.
- **Segundo defecto del mismo shader:** `2DWorldBatchiOS.fx` tenía la función de luz **antigua** (`lightColor` con `OutsideLight`/`MaxLight`) que el C# actual nunca asigna (solo asigna `OutsideDark` y `MinAvg`). Con iluminación avanzada la luz salía con alfa 0 y paredes/objetos quedaban translúcidos.
- **Solución:** `2DWorldBatchiOS.fx` ahora hace `#include "LightingCommon.fx"`, usa `lightProcessLevel`/`lightInterp2D` y `gammaMul*` igual que el shader de escritorio; recompilado a `Content/Android/Effects/2DWorldBatchiOS.xnb`.
- **Resto de shaders (revisados):** `GrassShaderiOS`, `VitaboyiOS`, `RCObjectiOS` y `SpriteEffectsiOS` **no son copias**: son envoltorios de 5–6 líneas (`#define SIMPLE 1` + `#include` del shader de escritorio), así que ya usaban la luz actual. Se recompilaron los 18 `.fx` de `ContentSrc/Effects` con la herramienta local y **17 `.xnb` de `Content/Android/Effects` salen idénticos byte a byte** a los del repo, es decir, los `.xnb` estaban en sincronía con el fuente. La única copia divergente era `2DWorldBatchiOS.fx`.
- **Otras diferencias portadas en `2DWorldBatchiOS.fx`** (no eran de luz, pero el C# las espera):
  - Faltaban los parámetros `PxOffset`/`WorldOffset` (el C# los asigna con `?.`, así que fallaban en silencio). Los usa `WorldPlatform2D.SetShaderOffsets` para dibujar las miniaturas de objetos del catálogo; ahora `vsZSprite` los aplica igual que el shader de escritorio.
  - `psZDepthSprite` ahora usa la lógica de habitación especial del shader actual (`col > 252` en la última fila: 254 invierte, 253 gris, 255 = no iluminar).
- **Qué se conserva a propósito del iOS:** profundidad por software (`depthMap`, `unpackDepth`, `screenPos` float4 con `sP`), una sola salida `COLOR0` y sin `DEPTH0`/`COLOR1`. No cambiarlo: es lo que permite funcionar sin `gl_FragDepth`.
- **Regla práctica:** cada vez que se edite un `.fx`, hay que recompilarlo a `.xnb` (ver sección 0) y copiarlo a `Content/Android/Effects/`; el APK empaqueta ese directorio. Para ver si un `.xnb` está desfasado, compilar el `.fx` y comparar con `cmp`.
- **Mezcla Min/Max:** la iluminación avanzada (`LMapBatch`, `WallComponentRC.DrawLMap`) usa `BlendFunction.Min/Max`, que MonoGame 3.8.4 en Android rechaza (`ArgumentException` en `GetBlendEquationMode`). **Solución:** `GLBlendEmulation` (`tso.common/Utils`): entrega a MonoGame un `BlendState` con `Add` y fija `GL_MIN`/`GL_MAX` con `glBlendEquationSeparate` (P/Invoke a `libGLESv3.so`); `Reset()` al terminar cada método (envoltorios `*Internal` en `LMapBatch`). Se activa con `GLBlendEmulation.Enabled = true` en `MainActivity`. Funciona porque MonoGame solo reenvía la ecuación cuando cambia el `BlendFunction` del estado y todos nuestros estados usan `Add`.
- **Modo en Android:** `LightingMode = 3` (igual que Windows, que además usa `ComplexShaders`). Costo medido en Release: ~53 FPS (modo 0) vs ~50 FPS (modo 3).
- **No verificado aún:** el aspecto exacto del atardecer (6 PM) tras la corrección; revisar si queda naranja y no rojo.

## 5. Otros pendientes conocidos

- `***MISSING***` en los nombres de necesidades del panel de Sims (cadenas STR no encontradas; ver idioma `LanguageCode` y carga de `STR`).
- `VMTranslator`: Windows usa `VMAOTTranslator`; Android corre con el traductor por defecto. Revisar si afecta al rendimiento.
- La pantalla del vecindario es 4:3 con bandas a los lados (diseño del juego).
- Residuo de debug anterior: `Console.WriteLine(targElem)` en `UILoadProgress.cs:71` escribe un número por frame durante la carga.
- Compilar Release con AOT por perfil falla en `Common.Logging` (`System.Configuration.IConfigurationSectionHandler`).
- `targetSdkVersion=33` en el manifest (aviso XA1006).
