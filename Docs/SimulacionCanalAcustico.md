# Simulación de canal acústico

**Análisis → Simulación de canal** genera una trama digital, conserva el buffer emitido y entrega las muestras transformadas a los receptores de texto de AcousticLink. La opción BFSK emite un texto en A. FDM emite A y B simultáneamente con uno de los seis perfiles de amplitud del emisor. Los dos modos usan 48 kHz, símbolos de 100 ms, mensajes de 1–8 bytes UTF-8 y el protocolo vigente. Hamming (7,4) y la recuperación de borrados de datos se habilitan explícitamente. FDM usa por defecto la tolerancia de la Etapa 1. El control **Preámbulo estricto** cambia ese criterio para comparar recepciones sobre las mismas muestras.

El fallo observado en el aula real quedó sin una grabación ni mediciones. **Aula simulada** combina una hipótesis de atenuación, filtrado, reflexiones y murmullo. Sus valores son configurables y su resultado tiene alcance digital.

En FDM, **Comparar los tres criterios** evalúa Referencia, Blando y Avanzado por correlación sobre las mismas muestras degradadas de cada ensayo. El resultado Avanzado agrega correlación, cobertura energética, marcador y posición por canal. Los CSV que incluyen Avanzado agregan diagnósticos de búsqueda y tiempos. El JSON registra la selección Avanzado para repetirla. Los datos y el esquema del CSV histórico se conservan. La matriz nueva y el comando de reproducción están en [Sincronización avanzada](SincronizacionAvanzada.md).

## Arquitectura

- `Signals/AcousticChannelConfiguration.cs` define y valida los parámetros. `AcousticChannelSimulator.Apply` procesa muestras mono y devuelve una copia transformada con métricas. Puede usarse fuera de WPF.
- `Experiments/AcousticSimulationExperiment.cs` reutiliza los generadores y receptores de texto existentes. Evalúa los bits con las rutinas de Análisis después de que el receptor determine sincronización, longitud y CRC.
- `Experiments/AcousticSimulationExport.cs` exporta señales, resultados y configuración. La pestaña WPF coordina la ejecución y presenta el resultado sin usar los servicios de audio del sistema.
- Comparación BFSK/FDM sigue igualando el RMS de señales generadas a 0,05. Simulación conserva el nivel emitido, también cuando se cambian los perfiles.

## Orden y modelos

1. **Emisión.** Se conserva el buffer del generador. El escenario ideal devuelve una copia exacta.
2. **Respuesta desigual.** Se aplican biquads paramétricos de recorte centrados en las medias geométricas de las portadoras de A (≈1510 Hz) y B (≈3332 Hz), en ese orden, con Q = 1. Los valores en dB corresponden al centro. La curva también afecta las frecuencias vecinas y puede solaparse con la otra banda. El recorte se calcula sobre la duración emitida con estado inicial en reposo.
3. **Atenuación.** La ganancia de amplitud es 10^(−dB/20), con 0–40 dB. A 20 dB la amplitud se reduce a un décimo y la potencia a una centésima.
4. **Reflexiones.** Se suman hasta seis copias de la ruta directa ya filtrada y atenuada, con retardos de 1–500 ms y ganancias de −0,95 a 0,95. Se redondean los retardos a muestras y se conserva la cola hasta el retardo efectivo máximo. El modelo usa un número finito de trayectorias sin realimentación. Sus parámetros representan una respuesta discreta simplificada.
5. **Ventana de observación.** Se anteponen los silencios iniciales y el desplazamiento adicional (0–100 ms) y se agrega el silencio final. Cada valor en ms se convierte a muestras redondeando al entero más cercano. Por ejemplo, un desplazamiento de 37 ms son 1776 muestras a 48 kHz. La duración máxima total es 30 s.
6. **Ruido continuo.** Puede apagarse o elegirse ruido blanco gaussiano (Box–Muller), murmullo sintético o WAV local. El murmullo suma tres fuentes gaussianas filtradas alrededor de 320, 740 y 1550 Hz, con envolventes lentas y diferentes fases. El modelo permite variación temporal y espectros desiguales.
7. **Interferencias tonales.** Se suman hasta seis senoides con frecuencia bajo Nyquist, amplitud, fase inicial, comienzo y duración. El comienzo se mide desde el inicio de la observación. Para comparar selectividad, se pueden usar 600 Hz fuera de las bandas, 1870 Hz cerca de la portadora de 1900 Hz o 1200 Hz sobre la portadora de A.
8. **Impulsos.** Se añaden hasta 50 ráfagas breves de ruido uniforme con amplitud máxima y duración configurables. La ubicación determinista puede abarcar la observación completa o limitarse por completo a la cabecera o los datos. Los dos últimos modos son inyecciones controladas con conocimiento de la trama. Se conservan las posiciones efectivas.
9. **Saturación.** Si se activa, cada muestra se limita a ±umbral. Se registra cantidad y porcentaje de muestras recortadas y pico previo y posterior.
10. **Recepción y evaluación.** Las muestras finales pasan al receptor activo. El experimento compara sus resultados con la referencia transmitida.

Las reflexiones conservan la cola aunque se deje en cero el silencio final. El ruido continuo se extiende por esa cola y por los márgenes de observación. Los tonos e impulsos se agregan después de medir el ruido continuo. El canal preserva las amplitudes resultantes, incluido el recorte opcional.

### SNR y nivel fijo

La ventana de referencia arranca con el primer símbolo y dura exactamente lo mismo que el buffer original. Incluye las reflexiones que caen dentro de ese intervalo. Los silencios agregados y la extensión de cola quedan fuera. Se mide la potencia media de la señal lineal en esa ventana y la de la secuencia de ruido antes de sumarla. Los niveles de ruido calculados corresponden a las muestras float32 sumadas.

- **SNR objetivo (−10 a 30 dB).** Se fija la potencia de ruido a `Pseñal × 10^(−SNRobjetivo/10)`. La secuencia se escala por la raíz de la razón entre potencia objetivo y potencia generada.
- **RMS fijo (0 a 1 digital).** Se fija la potencia de ruido a `RMS²`. Para comparar perfiles manteniendo ventana y semilla, cada repetición reutiliza la misma secuencia y nivel. El cambio de SNR proviene de la amplitud de emisión, atenuación o filtrado de la señal.
- **SNR obtenida.** Es `10 × log10(Pseñal/Pruido)` antes de los tonos, impulsos y saturación. Si alguna potencia es cero queda vacía. Una entrada silenciosa con SNR objetivo aporta potencia de ruido objetivo cero. Los controles sin transmisión con ruido utilizan RMS fijo.

El RMS total observado describe el buffer final completo. Los picos y RMS están en unidades digitales relativas a escala completa. Los dB de atenuación y SNR son relaciones de muestras.

### WAV de fondo

Se aceptan WAV PCM de 8/16/24/32 bits o IEEE float32, con 1–8 canales, 8–192 kHz y hasta 30 s. Se promedian canales a mono. El remuestreo usa interpolación lineal periódica y, al reducir la frecuencia, un promedio de submuestras. Es una conversión acotada para un modelo de interferencia y ofrece rechazo limitado fuera de banda. La semilla elige el cuadro inicial, y el archivo se recorta o repite hasta completar la observación. Se registra cuadro inicial, formato, número de cuadros y SHA-256. Una fuente sin potencia en la ventana elegida se rechaza si requiere un nivel positivo. La app mantiene la grabación en memoria, y las exportaciones de configuración y resultados guardan su huella y formato.

## Escenarios iniciales

| Escenario | Configuración inicial |
| --- | --- |
| Canal ideal | Sin alteraciones |
| Ruido leve, moderado e intenso | Blanco con SNR de 20, 10 y 0 dB, respectivamente |
| Atenuación importante | 20 dB, blanco fijo a RMS 0,035, desplazamiento 37 ms, final 160 ms |
| Reverberación | 35/80/140 ms, ganancias 0,45/0,26/0,14, desplazamiento 37 ms |
| Murmullo sintético | SNR 0 dB, desplazamiento 37 ms |
| Aula simulada | 12 dB de atenuación general, 12 dB nominales al centro de B, las tres reflexiones, murmullo RMS 0,05, inicio 100 ms + 37 ms y final 260 ms |
| Interferencia sobre portadora | 1200 Hz a amplitud 0,11 desde el principio de la observación |
| Personalizado | Parámetros editables a partir de una configuración ideal |

## Uso, repeticiones y exportación

1. Elegir escenario inicial, modalidad, mensajes, perfil de amplitud y protección. Editar el canal si hace falta. **Perturbaciones avanzadas** reúne respuesta por bandas, desplazamientos, ecos, tonos, impulsos y saturación. La lista de tonos admite frecuencia, amplitud, fase, inicio y duración por línea. La de reflexiones admite retardo y ganancia por línea.
2. **Ejecutar simulación** procesa una configuración. **Ejecutar serie** admite de 1 a 20 repeticiones por valor y puede recorrer SNR (30, 20, 15, 10, 5, 0, −5, −10 dB), atenuación (0, 6, 12, 20, 30, 40 dB) o los seis perfiles FDM. El barrido SNR conserva el tipo de ruido o activa blanco si estaba apagado. Para perfiles y atenuación se exige ruido apagado o RMS fijo. **Cancelar** interrumpe la ejecución.
3. Seleccionar un ensayo para ver recepción por canal e **Inspeccionar señales** para ver sus ondas y espectros. La escala vertical de las ondas se comparte. Cada espectro se expresa en dB relativos al pico de esa señal y muestra frecuencia en Hz. La serie conserva métricas y los buffers del primer ensayo. Las demás señales se regeneran al pedirlas, usando la misma configuración.
4. Guardar señales como WAV mono IEEE float32, con la tasa efectiva y sin normalización. Este formato conserva muestras fuera de ±1 y se reabre con el importador actual. Un reproductor o una conversión a PCM entero puede recortarlas o cuantizarlas.
5. **Exportar CSV** genera filas por canal y agregadas por grupo. Incluye origen `Simulación digital`, identificadores de serie, configuración JSON por fila, parámetros, diagnósticos de recepción y denominadores. El CSV de audio observado conserva su esquema. **Guardar JSON del ensayo** guarda una configuración versionada y **Abrir JSON** carga sus parámetros. Si se usó WAV local, seleccionar el archivo original antes de abrir su JSON para comprobar la huella.

En FDM, **Criterio FDM** permite elegir Referencia, Blando experimental, Comparar referencia y blando, o Preámbulo estricto. Al comparar, cada combinación de parámetros y semilla genera un solo búfer degradado y lo entrega a ambos receptores. Los ensayos y grupos identifican su criterio. Los resultados muestran el contraste de alineación, soporte medio y cantidad de borrados con soporte, así como el ajuste temporal. Los JSON de ensayos blandos incluyen `SoftFdm: true`. Los anteriores se abren como referencia o estrictos según su configuración. El CSV conserva sus columnas y registra el criterio blando en el JSON de configuración que ya incluye cada fila. La [evaluación de la Etapa 3](DeteccionBlanda.md) conserva la línea base de esta página.

### Reproducibilidad

La realización depende de los mensajes, parámetros, semilla, muestra de partida del WAV y versión del código. Para cada valor de un barrido se usan `semilla_base + i`, con aritmética de 32 bits, desde `i = 0`. Las etapas aleatorias usan SplitMix64 con estados iniciales separados para ruido continuo, posición WAV e impulsos. Activar impulsos conserva las muestras del ruido continuo. La secuencia de números uniformes está definida por el código. Las operaciones de punto flotante y las funciones trigonométricas pueden introducir diferencias mínimas entre runtimes o arquitecturas. Para comparar decisiones en un umbral conviene conservar el WAV exacto o usar la misma versión y entorno.

## Lectura de resultados

- **Sincronización.** Se indica por canal. FDM puede aceptar uno o ambos canales. La posición y los borrados de preámbulo se informan para cabeceras aceptadas. Los contadores de búsqueda representan posiciones y, cuando se indica, cabeceras por posición y canal. Una sola trama puede producir varias posiciones candidatas.
- **Recepción.** Los estados diferencian cabecera ausente o ambigua, longitud o bloque inconcluso, trama truncada, longitud inválida, CRC incorrecto y texto válido. La validación exige un texto decodificado con CRC correcto. La coincidencia con la referencia es un campo aparte.
- **BER.** Los bits erróneos se dividen por los comparados. El bloque se evalúa sin preámbulo, marcador ni relleno. Antes de Hamming se compara el bloque codificado y, si está habilitado, después se compara el bloque reconstruido. Borrados o datos faltantes reducen cobertura. La BER queda vacía sin bits comparables.
- **Cobertura agregada.** La cobertura alineada usa como denominador los bits esperados de los canales alineados. La global incluye los bits esperados de todos los envíos, incluso si falta sincronización. El CSV conserva ambos denominadores y la cantidad de observaciones sin BER. Hamming informa inversiones intentadas y borrados recuperados. El CRC indica la validez final.

## Línea base digital

La matriz se reproduce con `dotnet run -p:NuGetAudit=false --file checks/RunAcousticSimulationBaseline.cs -- Docs/Experimentos/LineaBaseSimulacion.csv`. La ejecución usa FDM, «Hola» y «Mundo», semillas 1447–1449 por configuración, repetidas entre perfiles y criterios. El script fija esta selección antes de interpretar los resultados. Incluye Original, Equilibrado reforzado y Potenciado sin Hamming en siete escenarios. Añade Hamming con recuperación en tres escenarios y un par estricto/tolerante reproducible para dos escenarios. También registra silencio, blanco, murmullo, tonos y una combinación sin emisión, en observaciones de 4,8 segundos.

El [CSV de la línea base](Experimentos/LineaBaseSimulacion.csv) contiene **102 observaciones en 34 configuraciones**. Las 204 filas por canal y 34 agregadas incluyen configuración, sincronización, estado CRC y denominadores. La repetición con la misma compilación produjo el mismo CSV byte por byte. La siguiente tabla muestra grupos sin Hamming y con criterio tolerante. Cada grupo usa **3 transmisiones**. Cuando una fila reúne perfiles, el resultado indicado se observó por separado en cada uno.

| Escenario y perfil | A/B sincronizados | A/B válidos | Ambos / alguno válidos | BER previa | Cobertura global | Canales sin BER |
| --- | --- | --- | --- | --- | --- | ---: |
| Ideal, blanco a 0 dB o murmullo a 0 dB, cada perfil | 3 / 3 | 3 / 3 | 3 / 3 | 0/456 | 456/456 | 0 |
| Atenuación de 20 dB y RMS fijo, Original | 3 / 3 | 2 / 3 | 2 / 3 | 0/455 | 455/456 | 0 |
| Atenuación de 20 dB y RMS fijo, Equilibrado reforzado o Potenciado | 3 / 3 | 3 / 3 | 3 / 3 | 0/456 | 456/456 | 0 |
| Reverberación o Aula simulada, cada perfil | 0 / 0 | 0 / 0 | 0 / 0 | — | 0/456 | 6 |
| Tono de 1200 Hz, Original o Equilibrado reforzado | 0 / 3 | 0 / 3 | 0 / 3 | 0/240 | 240/456 | 3 |
| Tono de 1200 Hz, Potenciado | 3 / 3 | 3 / 3 | 3 / 3 | 0/456 | 456/456 | 0 |

Con Hamming y recuperación, ideal y blanco a 0 dB validaron ambos canales en 3/3 intentos por perfil evaluado. La BER fue 0/798 antes y 0/456 después, con cobertura completa en las dos etapas. Aula simulada obtuvo 0/3 intentos con sincronización o mensajes válidos para Original y Potenciado; los seis canales de cada grupo quedaron sin BER. La comparación estricta/tolerante con Potenciado conservó los mismos resultados en las tres semillas de murmullo (3/3 con ambos CRC válidos) y del aula (0/3). El check de robustez FDM de la Etapa 1 conserva los casos donde sí divergen los dos criterios.

En la observación individual **BASE-07-01** (Original, semilla 1447, atenuación de 20 dB), A sincronizó a 39 ms, comparó 71/72 bits sin errores y tuvo un símbolo inconcluso. El CRC de A quedó sin comprobar y B validó «Mundo». Para esta semilla, los tres perfiles compartieron RMS de ruido 0,035. La SNR digital fue −13,38 dB para Original, −7,36 dB para Equilibrado reforzado y −2,93 dB para Potenciado.

Las 15 observaciones sin emisión produjeron cero posiciones con marcador exacto, cero posiciones aceptadas y cero mensajes válidos. Estos contadores describen cinco configuraciones y tres semillas por configuración.

Los casos ideales y los modelos matemáticos de `VerifyAcousticChannel` y `VerifyAcousticSimulation` actúan como regresión estable. Para contrastar mejoras de la Etapa 3 quedan reservadas las semillas **3821–3823** para Aula simulada y **6203–6205** para reverberación con interferencia de 1870 Hz, amplitud 0,035, fase 30°, entre los 200 y 3400 ms. Usar los mismos mensajes y perfiles, evaluar primero con el receptor de esta etapa y conservar las muestras al comparar detectores. Agregar un barrido alrededor de los casos con cabeceras o datos inconclusos permite observar si cambia el patrón de decisiones de Goertzel.

La matriz es una muestra digital acotada. La acústica real incorpora directividad, respuesta dependiente de posición, control automático de ganancia, múltiples trayectorias, no linealidades y ruidos que requieren mediciones. Quedan pendientes los ensayos entre dispositivos con captura WAV y ajustes registrados en ambiente controlado y en el aula.

## Calibración adaptativa en simulación

El selector de detector permite usar el modo fijo, adaptativo de ruido o adaptativo completo. La comparación de detectores conserva el criterio de sincronización seleccionado. Por semilla y configuración genera un solo búfer degradado y entrega ese búfer a los tres receptores. La pantalla identifica el detector solicitado y el modo que pudo aplicarse con el perfil. El modo fijo y la sincronización Referencia son los valores iniciales.

El simulador obtiene las estadísticas de ruido de cuatro segundos sin emisión. Para medir respuesta usa la secuencia de Calibración de tonos de 0,8 s y pausas de 0,2 s. El canal conserva atenuación, respuesta por frecuencia, reverberación, tonos ambientales e impulsos aleatorios según corresponda a cada observación. La grabación de tonos conserva al menos 200 ms de margen inicial y final. La estimación localiza la secuencia a partir de las muestras. Los impulsos limitados a cabecera o datos requieren la transmisión de evaluación y se omiten en las observaciones de calibración.

Las semillas de observación ambiental y de tonos se derivan de la semilla de evaluación con máscaras XOR diferentes. En SNR objetivo, el sintetizador usa la potencia de la ruta lineal en la ventana de evaluación para derivar un RMS ambiental absoluto e igualar el nivel de ruido en las tres observaciones. En un control sin señal con SNR objetivo se toma como referencia el RMS nominal del tono de amplitud 0,15. La configuración exportada de ese control registra el RMS fijo utilizado. El estimador recibe solo muestras observadas. El receptor recibe el perfil estimado y el búfer degradado. Los bits y el origen real se consultan después para calcular métricas y explicar diferencias.

La fuente WAV circular sigue disponible para el detector fijo. Las comparaciones adaptativas usan ruido blanco, murmullo sintético o silencio. Repetir un WAV corto puede entregar las mismas muestras de ruido durante la calibración y la evaluación. La calibración por importación de WAV se realiza en la pantalla Calibración con observaciones propias.

El ensayo permite simular atenuación selectiva alrededor de una frecuencia con el mismo biquad paramétrico de la respuesta por bandas y un factor de calidad de 12. También incluye controles de alternancia sin marcador de trama y perfiles generados antes de un cambio de ambiente. Si se recortan las muestras mediante un límite artificial bajo, la estimación de saturación de escala completa puede pasar por alto ese recorte.

Las exportaciones adaptativas de Simulación incluyen el modo, estado efectivo del detector, semillas de calibración, RMS ambiental de generación, tiempo de calibración y estadísticas estimadas por ventana y portadora. La BER y la cobertura usan decisiones del mismo detector que procesó la trama. El JSON de configuración permite repetir el experimento a partir de sus parámetros y semillas. Los controles sin trama, la atenuación selectiva y los entornos de calibración distintos de la evaluación se ejecutan mediante la API experimental. El CSV histórico de referencia conserva sus columnas. Los escenarios, denominadores y resultados de la Etapa 5 se documentan en [Calibración adaptativa](CalibracionAdaptativa.md).

## Verificación de la Etapa 2

- Compilación de `AcousticLink.slnx` con SDK .NET 10 y `-p:NuGetAudit=false`, con cero advertencias y cero errores.
- Los 52 checks previos se ejecutaron desde una copia del commit `a21606c`. La regresión de la etapa conserva ese inventario y suma `VerifyAcousticChannel`, `VerifyAcousticSimulation` y `VerifyAcousticSimulationWorkspace`. La navegación compacta comprueba las seis pestañas de Análisis en orden.
- La escucha sintética temporizada pasó con bloques de 100 ms, con `ACOUSTICLINK_SMALL_BLOCKS=1` y con `ACOUSTICLINK_COMPARISON_LOAD=1`. Los casos ejecutados no rechazaron bloques.
- Los renders STA fuera de pantalla comprobaron 1366 × 768, 1093 × 614 (equivalente lógico de 125 %) y el mínimo de 820 × 600. Incluyeron señales, espectro y pérdidas de sincronización. Quedan sin comprobar el DPI físico y la interacción con diálogos nativos. Los formatos de exportación se ejercitaron por API.
- Las revisiones independientes comprobaron el tratamiento de semillas, la cancelación y carga de WAV, la validación de referencias, el alcance del filtro, la navegación y la lectura de resultados. La verificación de esta etapa se limitó a señales digitales.
