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
- La app arranca en la pantalla del vecindario. **Para probar sin tocar nada:** crear `/sdcard/Simitone/autostart.txt` con el número de casa (`7` = tutorial: Bob y Betty). La app entra directo a esa casa a los ~7 s (log `AUTOSTART house 7`). Borrar el archivo para volver al comportamiento normal (`adb shell rm /sdcard/Simitone/autostart.txt`). Alternativa sin archivo: `adb shell input tap 132 125` (botón de familia) con la pantalla del vecindario ya cargada.
- Cuidado en Git Bash: rutas como `/sdcard/...` se deforman (MSYS) en comandos `adb`; usar PowerShell o `MSYS_NO_PATHCONV=1`. Si `adb` se cuelga o el teléfono "desaparece", re-enchufar/ reautorizar la depuración USB; un `adb install` cortado deja instalado el APK anterior sin avisar (comprobar `dumpsys package com.simitone.android | grep lastUpdateTime`).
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

### 2b. Sims del lote del tutorial (Bob y Betty) se van solos y desaparecen

- **Síntoma:** al entrar a la casa del tutorial (casa 7, familia 1) los Sims salen del lote a los pocos segundos y dejan de aparecer en el panel; con otras familias (p. ej. Lápida) no pasa.
- **Cadena real (medida con logs):** `person main (8193) → person main loop (8283) → process visitors (8320) → visitor leave - with dialog (8317) → set to leave (Global 374) → VMRemoveObjectInstance`. O sea, el propio guion del juego trata a Bob y Betty como **visitantes** y los manda a irse.
- **Por qué:** `PersonType` pasa de 0 a 1 a los 4 s de cargar el lote, ejecutado por `8283:20` (`MyPersonData[PersonType] := Tuning[16897]`, `Global.iff BCON 260 "Person Types"[1]`). Ese nodo pertenece a la rama "el lote *no* es residencial" de `person main loop` (nodos 17-22, a la que se llega solo si `G321 "Is lot a Residential Lot?"` da falso). **El hilo de Bob y Betty no llegó ahí por la comprobación:** el guardado del lote los trae congelados en mitad de esa rama (saved node 18). Al reanudar, se vuelven visitantes aunque el lote sí es residencial (`ZoningDictionary[7] = 0`, `Global[10] = 7`, `Global[9] = 1`, ambos con `famNum=1`, `type=0` justo después de cargar).
- **Descartado:** el diccionario de zonas (la casa 7 es `residential`), `Global[10]`/familia activa (correctos), `InheritNeighbor` (solo corre en las miniaturas del selector de casas, con familia nula, y no afecta al lote real).
- **Solución:** `VMTS1ActivatorNew.ConvertThread` reubica en el nodo 54 (la comprobación de lote residencial) los hilos de personas cuyo frame `8283` esté en los nodos 17-22, tras verificar la firma de la rutina (`Instructions[54]` llama a la BHAV 321 e `Instructions[20]` es una expresión). Log: `TS1_PERSON_LOOP_REWIND`.
- **Pendiente/ojo:** no sé cómo evita esto el juego original (quizá su estado guardado o su motor lo corrige de otra forma). Si otro lote guardado deja a Sims en otros nodos de la misma rama, habrá que ampliar el rango. No tiene relación con el bloqueo de construcción del tutorial.

### 2c. `***MISSING***` en el panel de necesidades

- **Causa:** la tabla de cadenas `f102` (nombres de necesidades) no estaba cargada en Android: viene de `FSO.Content.TSO/Content/UI/uitext/english.dir/_f102_motivestrings.cst`. Fallaba por tres motivos: ese directorio **no se empaquetaba** en el APK; `ContentStrings.Load` lo leía con `Directory.GetFiles`/`File.ReadAllLines` (no sirven con assets del APK); y el port había movido la carga de esas cadenas al `else` del modo TSO, así que en TS1 nunca se cargaban.
- **Solución:** `ContentStrings` carga siempre las cadenas de FreeSO y lista/lee con una vía de reserva para el AssetManager (`ListFilesAny`/`ReadAllLinesAny`); `Simitone.Android.csproj` empaqueta `FSO.Content.TSO/Content/UI/uitext`.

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

- `VMTranslator`: Windows usa `VMAOTTranslator`; Android corre con el traductor por defecto. Revisar si afecta al rendimiento.
- **Toque que se "corre" tras un rato de partida (pendiente, empezar por aquí):** pasado un tiempo, al tocar un objeto para ordenar una acción el Sim va a un lugar muy lejano al tocado, "como si todo perdiera la posición". Reportado por el usuario; no investigado. Pistas: el toque a nivel de UI es exacto (medido con `adb input tap`), así que el desvío probablemente está en la conversión pantalla→tile del mundo (`UILotControl`: `World.EstTileAtPosWithScroll(pos / DPIScaleFactor)`, líneas ~436/939; también `UIObjectHolder`) o en un estado de cámara/zoom/scroll que se desincroniza (`State.PreciseZoom`, `SmoothZoomTimer`, `CenterTile`/`BoundView`). Probar: tocar un punto conocido varias veces durante la partida y registrar el tile estimado vs el esperado; comparar con y sin pausar/rotar/hacer zoom.
- **Hacer que el tutorial funcione correctamente (objetivo del usuario, pendiente):** hoy el lote del tutorial (casa 7, familia Newbie: Bob y Betty) carga y los Sims ya no se van (ver 2b), pero su lógica de tutorial no está implementada. Lo que se sabe:
  - `VMGenericTS1Call` no implementa las llamadas del tutorial: `0 HouseTutorialComplete`, `8 FamilyTutorialComplete`, `9 ArchitectureTutorialComplete`, `13 AbortInteractions`, `3 PullDownTaxiDialog`, entre otras (caen en `GOTO_TRUE` por defecto). Sí están `10 DisableBuildBuy` / `11 EnableBuildBuy`.
  - `VMContext` tiene un comentario `//Sims 1.0 tutorial` junto a los opcodes 11-14 y varias primitivas pueden no estar registradas: `VMThread.ExecuteInstruction` ahora registra `UNKNOWN_PRIMITIVE opcode=...` (una vez por opcode) y `VMGenericTS1Call` registra `TS1_GENERIC_CALL` (una vez por modo) en logcat; jugar el tutorial y leer esos logs dará la lista exacta de lo que falta.
  - Hipótesis del usuario: en Sims 1 el tutorial bloquea construir/comprar hasta terminarlo; eso encajaría con `DisableBuildBuy`/`EnableBuildBuy` y `VMGenericTS1Call` modo 0/8/9.
  - Hay un `UserData/Tutorial.FAM` (317 KB) en los datos del juego que el código no referencia.
  - Cómo investigar: jugar el tutorial desde el principio con `adb logcat -d | findstr "UNKNOWN_PRIMITIVE TS1_GENERIC_CALL"`, y decodificar las BHAV de los objetos del tutorial con el desensamblador de los scripts de este documento (parser de `Objects.far`/`Global.far`).
- **Restricción de diseño: habrá dos modos, 2D y 3D, y ambos deben ser usables y rápidos.** Primero se arregla el 2D, pero lo específico de un modo no debe interferir con el otro: ponerlo detrás de comprobaciones explícitas de modo (`CameraMode < _3D` / `!Enable3D`) y anotar a qué modo afecta. Android corre hoy solo en 2D (`Enable3D=false`); el 3D nunca ha corrido aquí (necesita MRT/`gl_FragDepth`). Piezas globales a revisar para el 3D: el flag `SoftwareDepth`, `PPXDepthEngine.InheritDepthStencil`, el cambio de `AvatarComponent.DrawAvatarMesh` y `GLBlendEmulation`.
- **Stutter de cámara (medido, plan de raíz):** cada regeneración de la superficie estática cuesta ~50 ms de GPU y ocurre al salirse del margen de 512 px y, en reposo, cada ~1 s por la luz según la hora. Plan: (1) renderizar el mundo 2D a resolución lógica (hay una línea comentada con `DPIScaleFactor` en `PPXDepthEngine.InitScreenTargets`; podría explicar también el drift del toque), (2) doble buffer con precarga y regeneración repartida en varios frames, (3) menos cambios de render target / `PreserveContents` en Adreno. Herramientas: `FrameProfiler` (máximos por sección en la línea `FPS` del logcat) y `/sdcard/Simitone/gpusync.txt` (`glFinish` por sección). El parche `TimeOfDayStep = 0.004` de `MainActivity` es un workaround y se quitará.
- La pantalla del vecindario es 4:3 con bandas a los lados (diseño del juego).
- Residuo de debug anterior: `Console.WriteLine(targElem)` en `UILoadProgress.cs:71` escribe un número por frame durante la carga.
- Compilar Release con AOT por perfil falla en `Common.Logging` (`System.Configuration.IConfigurationSectionHandler`).
- `targetSdkVersion=33` en el manifest (aviso XA1006).

## Telemetry & first stutter measurements (2026-10-04)
Tools: `tools/sim.ps1` (build / bench -Scroll N / log / hitches / shot), `FrameProfiler` HITCH lines + per-window p50/p95/p99, `.mcp.json` (adb-mcp, local only), scrcpy.
First bench (tutorial lot, RenderScale 2.03, 6 camera drags): p50 17 ms, p95 ~25, p99 ~40-50, ~5 hitches per 2 s window, 0 exceptions.
- Static surface regens by reason (44 total): `layers` x25, `scroll` x11, `light` x6, `objects` x1. So the main cause is NOT camera scroll but `TimedDynamicStaticLayers`: every object that changes goes dynamic (regen) and 2.5 s later back to static (second regen). Each regen = 25-130 ms (staticEnt dominates).
- Some hitches (150-330 ms draw) have no regen: internalDraw/entities/staticDraw/avatars spikes, only gc0+1 -> suspected first-use texture/sprite uploads. Not yet confirmed (needs TEX_LOAD notes).
- One 2.5 s update stall at lot load with 29 gen0 / 10 gen2 GCs (loading, not gameplay).

## 2D hot path & 3D mode experiment (2026-10-04)
- Root cost of 2D: software depth (`RenderPPXDepth`) = 3 render target switches per immediate sprite (~16 calls/frame, ~129 per static regen). `_2DWorldBatch.DrawImmediate` now queues sprites that do not overlap on screen and draws them with one color + one depth pass (`PPXDepthEngine.RenderPPXDepthBatch`, per-sprite stencil refs, cached DepthStencilStates). Calls per 2 s window 1700-2200 -> ~1100; `ppx` per frame 24-56 ms -> 2-16 ms. p99 only 45 -> ~38 ms: remaining hitches are NOT RT switches (suspect first-use texture uploads, still unmeasured).
- RenderScale is opt-in only (renderscale.txt): it blurs the pixel art, not a default fix.
- Partial static regen (`WorldStatic.PartialUpdates`, partial.txt) works mechanically but left visual artifacts (flat rectangle in the terrain): OFF by default. Main-frame cause of regens is `layers` (objects going dynamic/static every 2.5 s).
- `enable3d.txt` (Android): sets FSOEnvironment.Enable3D (SimitoneGame then starts in Full3D like PC). FIRST RESULT: renders correctly on the phone, p99 18-32 ms, 0-2 hitches/window, ppxCalls ~357/window, no static regens. FreeSO's own FSODroid/iOS shipped Enable3D=true with SoftwareDepth=true/UseMRT=false. PPXDepthEngine now also creates the depth RT when Enable3D && SoftwareDepth.
- Tools: tools/sim.ps1 (build, bench, start, scrolltest, log, hitches, shot). GPU kgsl counters are not readable without root; Snapdragon Profiler crashed for the user.
- ROOT CAUSE of the ~1 s/2.5 s "shaking" and constant full static regens in idle: `ObjectComponent.Update` re-registered every HideForCutaway object (all windows) as changed on every update while DynamicCutaway is active, so `TimedDynamicStaticLayers` moved them back to static every 2.5 s and they flipped to dynamic again 1 frame later (2 full regens per cycle, visible pop). Fix: `_CutawayDynamic` keeps them stably in the dynamic layer (ForceDynamic). Idle: 0 regens except `light`; p99 24 ms, 0-1 hitches/window.
- `_2DWorldBatch` immediate sprites are now queued and drawn by overlap level (sprites of a level never overlap -> 1 color + 1 depth pass per level, order of overlapping sprites kept). Static regen 30 -> ~20 ms, staticEnt 25 -> 13 ms.
- Remaining ppx callers per frame (~7): _2DWorldBatch.End (1), RenderCache (2), AvatarComponent.DrawAvatarMesh (2, forceDepth), sprite batches. Remaining regens: `light` (time of day, TimeOfDayStep workaround 0.004), `scroll`, `layers` (object use).
- 3D mode (enable3d.txt) performs very well but Sims are not drawn/broken: to fix after 2D.
- AMORTIZED static regen (`WorldStatic.AmortizedRegen`, `amortize.txt` on Android): the static surface is redrawn over several frames (~5 ms budget/slice, objects in chunks of 8 in draw order) into a second buffer pair (`BUFFER_STATIC_B`/`_DEPTH_B`), the displayed surface stays until the swap. Objects moved to static meanwhile stay drawn dynamically (`Layers.AwaitingSurface`). Global dirty (view/scroll/light/walls/object set) restarts the job; layers-only changes let it finish. Stencil reuse: whole stencil cleared (`ClearStencilAll`) when refs run high. Result (scroll bench): static section per frame 20-30 ms -> 7-9 ms, p99 20-30 ms, 0-2 hitches/window. Costs two more full-size RT pairs (memory) and a stale surface for ~4-6 frames after a global change.

## Tiled static surface and the "grass cut" bug (2026-10-04)
- `WorldStatic.TiledStatic` (`tiled.txt` on Android): static surface as a cache of 512x512 world-pixel tiles (color+depth RT pairs, LRU, one extra row/column prefetched in the movement direction). Camera moves only draw missing tiles; object layer changes redraw only the tiles they touch, same frame; global changes (light/walls/roof/object set) are redrawn into spare RT pairs and ALL visible tiles are swapped at once (no mixed lighting); zoom/rotation drops all tiles. Falls back to the old single buffer when PreciseZoom != 1, 3D or subworlds. Measured: p99 21-29 ms, 0-1 hitches while scrolling (was 35-50 ms, 2-6 hitches).
- ROOT CAUSE of the old "grass texture is cut / blade density collapses" artifact (also visible as tile seams in tile mode): the grass blade noise coordinate is `ScreenPos + ScreenOffset` (world pixel position). Far from the origin (> ~1000 px) float precision in the shader collapses and blades almost disappear (tiles at |x| >= 1024 had a quarter of the blade contrast). The noise texture repeats every 512 px, so `TerrainComponent` now sends `ScreenOffset` modulo 512 (`WrapNoiseOffset`) and the shader wraps explicitly with `frac(uv/512)` (GrassShader.fx; both Android xnb recompiled, use SEPARATE mgcb intermediate dirs per effect or the second build deletes the first output). Verified by dumping tile textures: blade-texture deviation now uniform (~6.5) across tile columns.
- Debug aids: `dumpsurf.txt` writes tile/surface textures to /sdcard/Simitone (slow, stalls), `FrameProfiler` counters tilesDrawn/tileSwaps/grassDrawn.
- Rejected/parked: partial scissor regen, amortized A/B big-buffer regen (z-buffer flicker, blank world), both kept behind flags (partial.txt, amortize.txt) and off.

## Full resolution zoom (highres.txt, 2026-10-04, experimental)
- Simitone's 2D zoom: `UILotControl.TargetZoom` (pinch/buttons, 0.25-2) snaps to {0.25, 0.5, 1} at rest (`UILotControlTouchHelper` ~l.268). The old code switched the world's sprite set (Near/Medium/Far) and stretched the backbuffer (`BackbufferScale`) between levels: that is the visible resolution change/pop.
- `FSOEnvironment.HighResZoom`: world zoom is always Near; zooming out sets `State.PreciseZoom` = TargetZoom (min `HighResMinZoom` 0.5: at 0.25 the view splits, dynamic objects and static surface at different scales). Sprite color textures get average-filtered mipmaps (`GenerateAvgMips`, no dark halos); `2DWorldBatchiOS.fx` pixelSampler is linear/mip when reducing, point when enlarging (depth sprites stay point, no mips). Android xnb recompiled.
- The cached static surface (tiles or single buffer) is only valid at PreciseZoom == 1. At PreciseZoom != 1 (HighRes) `BlueprintChanges` forces `DrawImmediate` (direct drawing every frame): at 0.5 p99 ~19-27 ms, fine. Leaving the tile path marks the surface dirty.
- Picking at PreciseZoom != 1: `WorldPlatform2D.GetObjectIDAtScreenPos` converts the tap with (tap - screen center)/zoom + center and renders the 1px ID buffer with zoom 1 (camera zoom neutralized with SilentPreciseZoom). Verified: tapping the fridge at 0.5 returns the refrigerator and its pie menu.
- Debug: `autozoom.txt` (1-3 or a decimal) sets the zoom a few seconds after entering a house (renamed autozoom.off on the phone).
- TODO: tiles for PreciseZoom != 1 (not needed at 0.5), make highres default after testing, 0.25 level.
- Grass blades vanishing in the outer part of a big view (seen at zoom < ~0.66, i.e. view wider than 4096 px, and in the old single buffer): the pixel shader interpolates `ScreenPos` at reduced (16 bit) precision, which loses whole pixels beyond ~2000-4000. Fix: `GrassShader.fx` vertex shader now outputs ScreenPos relative to the screen center (`-= ScreenSize*0.5`), depth lookups add 0.5 back, and `TerrainComponent` adds ScreenSize/2 to `ScreenOffset` (kept modulo 512) so the blade hash input is unchanged. Both Android xnb recompiled (separate mgcb intermediate dirs per effect).
- Tiles at a scale other than where they were drawn show their depth in the wrong scale (depth range depends on PreciseZoom), so Sims/objects disappear behind the floor until the zoom settles. Tiles are therefore only used at the resting scales (1 and, in HighResZoom, 0.5); between them everything is drawn directly (`BlueprintChanges`), and after arriving at a resting scale the view stays direct (`WorldStatic.TilesWarming`) until the blocks for that scale are drawn (budgeted).
- Light mosaic while moving (lighter/darker rectangular patches, mainly in the morning when the light changes fast): after a global change visible blocks are redrawn in the background and swapped at once, but new blocks entering the view already use the new light. `MinPendingPerFrame` guarantees progress while scrolling (mixed frames per light step went from 8+ to 1-5). Diagnostic counter `tileMixedGen`.
- Debug aids (Android, /sdcard/Simitone): highres.txt, autozoom.txt (1-3 or decimal) + nosnap.txt, zoomsweep.txt (continuous zoom 0.5-1.05), dumpsurf.txt, notiled.txt.

## Z-buffer / texture glitches while zooming or moving (code review, 2026-10-04; fixes not yet verified on the phone)
- Pixel shaders of the Android effects are compiled with `precision mediump float` (16 bit on Adreno). The software depth (`packDepth`/`unpackDepth`: 3 bytes in RGB), the depth comparisons, the depth-map lookup uv (`v.screenPos.zw`, 1/2048 steps on a 2712 px buffer = up to 1.3 px misreads) and the restore-depth offset (`backDepth`) all need 32 bit. `tools/patch_highp.ps1` rewrites `mediump` -> `highp  ` (same length) in 2DWorldBatchiOS/GrassShaderiOS/VitaboyiOS .xnb. MUST be re-run after every mgcb recompilation of those effects. Risk: GPUs without highp in fragment shaders (not this phone).
- Stencil wrap bug: each software depth batch takes its own stencil value (1..255); the counter wrapped to 1 WITHOUT clearing the stencil, so after >255 batches in one frame old marks equalled the new value and a sprite behind another overwrote its depth. Direct drawing (HighRes zoom between the resting scales) draws every object each frame, so it exceeded 255. `PPXDepthEngine.EnsureStencilRoom` now clears the stencil (`Clear(ClearOptions.Stencil)`) when the values run out (counter `stencilClears`).

## High resolution zoom, 32 bit depth and sprite filtering (2026-10-04, on by default; nohighres.txt turns it off)
- World zoom is always the Near sprite set; zoom in/out scales the VIEW (PreciseZoom 0.5..2), not a stretched bitmap, so 3D models and sprite edges are drawn at the real screen resolution. Sprite color textures have average-filtered mipmaps; `2DWorldBatchiOS.fx` pixelSampler is linear (min/mag). `samplePixel()` un-premultiplies the filtered color and keeps a pixel opaque if its nearest texel is opaque (otherwise thin lines appear between the sprites of one object, e.g. table/bed). Tiles are used at the resting scales 1 and 0.5 only; elsewhere the view is drawn directly.
- Pixel shaders are patched to highp (`tools/patch_highp.ps1`, re-run after every mgcb build of the world effects). Depth targets are R32F (`PPXDepthEngine.DepthSurfaceFormat`), shaders write/read the raw depth (SIMPLE variants) with `DEPTH_EPS` tolerance; stencil is cleared when the 255 values run out (`EnsureStencilRoom`).
- Tried and rejected: sharp-bilinear upscaler (`SharpUpscale`, off): softer/broken at fractional zooms.
- `refresh.txt` (60/90/120): frame rate target + `PreferredRefreshRate`; default 60 (not measured at 90/120).
- TimeOfDayStep 0.0015 (was 0.004): finer light steps so the floor does not visibly pulse when the light changes while the camera moves.
- Known: the wall mirror shows colored dots (they are in the original sprite art, a stippled reflection placeholder); not changed.
