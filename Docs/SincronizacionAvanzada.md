# Sincronización FDM por correlación · Etapa 4

La Etapa 4 parte de `2d7adcb54f8a5329acc1b0101d52e713a04eb930` en `feature/soft-symbol-detection`. Los datos históricos se conservan en [Detección blanda](DeteccionBlanda.md) y [Simulación de canal](SimulacionCanalAcustico.md).

La [Etapa 5](CalibracionAdaptativa.md) permite usar la correlación con evidencia adaptativa. Las reglas de cabecera y los criterios de independencia temporal se mantienen. Los resultados de este documento corresponden al detector fijo.

## Defecto y auditoría

En la reverberación histórica con «Hola» y «Mundo», el simulador inicia la emisión a 37 ms. Con el origen impuesto en 37 ms, ambos canales tienen energía, siete decisiones inconclusas en el preámbulo y un marcador inconcluso. El barrido diagnóstico anterior halló ambas cabeceras exactas y ambos CRC válidos a 57 ms. Los 20 ms de diferencia indican una posición efectiva favorable de las ventanas bajo esas trayectorias simuladas. La causa de la pérdida en el aula real sigue abierta porque faltan WAV y mediciones del montaje.

Referencia explora inicios con cabecera completa cada 20 ms e incluye el extremo final. Para cada posición evalúa primero el marcador exacto y concluyente `11010011` por canal. Luego exige el preámbulo `1010101010101010` con hasta dos borrados y cero decisiones contrarias. Las coincidencias a no más de un símbolo de la anterior forman un grupo. Ante un único grupo, refina ±20 ms alrededor de la mejor posición, a pasos de 1 ms. Ordena por cantidad de canales aceptados, contraste sobre intervalos de símbolo completos y, finalmente, borrados. Dos grupos separados causan ambigüedad en análisis de una grabación. Una misma posición sirve a los canales que pasan la verificación individual.

Blando usa esa adquisición y aceptación. Puede adelantar hasta 1 ms el mejor inicio convencional cuando conserva canales aceptados y máscaras de borrados y de soporte, pierde hasta 0,0001 de contraste convencional y mejora el soporte de los borrados. La zona útil de 57 ms no abría refinamiento con ninguno de los dos criterios anteriores.

Los símbolos duran 100 ms. Para decidir se analiza el 60 % central con límites redondeados desde el origen absoluto. El mínimo del detector FDM es 40 ms. Goertzel elimina la componente continua, usa las frecuencias nominales 1200/1900 Hz y 3000/3700 Hz, y normaliza la energía como `2·|X(f)|²/N²`. Cada banda exige energía dominante de al menos `9·10⁻⁶` y una razón de predominancia de al menos 4:1. La clasificación convencional compara la energía esperada con la contraria sobre símbolos completos, excluyendo las posiciones borradas para cada canal.

La búsqueda acumulada conserva el cursor, espera que cierre el grupo y reparte el refinamiento entre bloques. El receptor incremental conserva las decisiones de datos desde el origen confirmado. En escucha continua se fija la cabecera de la recepción activa, se busca la siguiente desde la zona posterior a las cabeceras, se conserva un solapamiento al rearmar y se emiten entradas con identificador de sesión y secuencia. Se mantiene la cola acotada y el límite de captura de 30 s.

## Adquisición por correlación

Para cada canal y cada símbolo del preámbulo, se usa el contraste firmado de `SymbolEvidence`, `c = (E1 − E0)/(E1 + E0)`, escalado por la energía mayor antes de dividir. Sea `sᵢ = +1` para un bit esperado 1 y `−1` para un 0. Sea `vᵢ = 1` si hay energías finitas y no negativas, energía positiva y presencia conforme al detector. Las demás ventanas aportan cero.

| Dato | Cálculo |
|---|---|
| Correlación | `Σ(vᵢ·sᵢ·cᵢ) / 16` |
| Cobertura energética | `Σ(vᵢ) / 16` |
| Soporte condicionado | `Σ(vᵢ·sᵢ·cᵢ) / Σ(vᵢ)`, disponible con evidencia válida |

Dos ventanas favorables perfectas aportan 2/16 a la correlación, aunque su soporte condicionado sea 1. También se cuentan aportes positivos y negativos. La puntuación describe compatibilidad con el patrón conocido. La cobertura energética mide ventanas con presencia, mientras la cobertura BER mide bits comparables. CRC y SNR tienen sus propias mediciones. Se usa el aporte acotado de cada contraste sin ponderación adicional por amplitud.

1. La búsqueda sondea celdas de 20 ms en orden temporal. Un canal abre una celda si un extremo obtiene correlación ≥0,25, al menos 12/16 observaciones con presencia y al menos 10 favorables. Si ambos canales quedan por debajo y un extremo conserva ≥10 observaciones, ≥8 favorables y correlación ≥0,10, se prueba el punto medio de 10 ms. Se incluyen los bordes disponibles de la grabación. Los máximos de la grilla gruesa y las celdas contiguas abiertas se contabilizan para diagnóstico.
2. Se examina cada celda abierta a 1 ms y se evalúa el borde final cuando cae entre pasos. El marcador exacto, el límite de dos borrados y el rechazo de decisiones contrarias gobiernan la aceptación. La periodicidad de dos símbolos explica coincidencias de preámbulo en otros orígenes, incluso dentro del bloque de datos. Un tono persistente aporta signos alternados, con cancelación del soporte medio cuando su predominancia es estable.
3. La selección preserva el contraste convencional de símbolo completo. Se comparte el mejor inicio común si su contraste por canal queda a lo sumo 0,01 por debajo del mejor inicio individual. De otro modo, cada canal conserva el suyo. Se exige separación de hasta un símbolo entre los inicios efectivos asociados. Un segundo grupo separado produce ambigüedad en la búsqueda manual, con independencia del CRC y de los textos de referencia.
4. Se interpreta longitud, Hamming si corresponde, CRC-32 y UTF-8 estricto por canal. Si el bloque principal está truncado por el origen seleccionado, el receptor puede comprobar una sola posición anterior ya aceptada, a hasta 1 ms y con la misma máscara de borrados y pérdida de contraste ≤0,001. La longitud debe coincidir y el bloque debe caber y validar CRC y UTF-8. Los bloques completos inconclusos, con CRC incorrecto o con UTF-8 inválido conservan su estado.

La caché de 4096 ventanas por buscador combina la posición inicial y el tamaño real de cada ventana. Reutiliza el resultado Goertzel de los cuatro tonos cuando se repite un intervalo. El cursor incremental procesa hasta 50 posiciones finas por avance en escucha, proporcional a las muestras nuevas. En bloques menores a 25 ms, comprueba el tiempo transcurrido entre sondeos y posiciones finas y difiere el trabajo restante. El objetivo es dedicar entre 2 y 8 ms por avance en esos bloques. Una evaluación ya iniciada puede superar esa duración. Al cerrar una captura, el buscador termina el trabajo pendiente. La espera se limita a grupos que todavía podrían cambiar la selección. El solapamiento de rearme Avanzado es 2,8 s y el descarte queda limitado por el cursor examinado y la primera cabecera del grupo pendiente. La lista de candidatos conserva los mejores inicios del grupo y sus alternativas adyacentes acotadas. La sesión expone contadores, máximos gruesos por canal y posiciones elegidas sin retener una traza temporal completa.

## Plan de evaluación

El plan reproducible está fijado en `checks/RunAdvancedSynchronizationExperiment.cs`. Las tres rutas reciben el mismo búfer degradado. Se conservan las condiciones de Etapa 2 y las semillas de desarrollo 1447–1449, las de Aula 3821–3823 y las de Reverberación + 1870 Hz 6203–6205. Las dos últimas series ya se exploraron en Etapa 3. La evaluación adicional, fijada antes de observar sus resultados, usa 7919–7920. Incluye Aula Potenciado, el escenario del tono de 1870 Hz Original y reverberación con 25 ms iniciales más 73 ms de desplazamiento, cola de 240 ms, reflexiones de 29/87/155 ms con ganancias 0,39/0,29/0,12 y ruido blanco RMS fijo 0,012 en los tres perfiles. Se agregan pasos de regresión para 1200 Hz, 1897 Hz, ideal desplazado, variantes con Hamming y controles de ocho segundos sin emisión.

La exportación incluye adquisición, tiempos y asignaciones de la recepción, estados de canal, coincidencia, BER y coberturas cuando la serie incluye Avanzado. Los JSON agregan `AdvancedFdm` solo cuando está activo. Se preserva la exportación original de series históricas.

## Resultados digitales

Se ejecutaron 128 tripletas en 47 configuraciones. De ellas, 112 contienen una transmisión y 16 son controles de canal. Referencia y Blando coincidieron en cabeceras y mensajes válidos en la matriz. Las 102 observaciones históricas de Etapa 2 conservaron el SHA-256 `424f9613f170027272178b710a48f48c667923a62cfa535d78e8cc5a21ec6cdf`. También se reprodujeron los 63 pares de Etapa 3 mediante `RunSoftSymbolExperiment.cs`.

| Criterio | Cabeceras A / B | CRC y texto válidos A / B | Ambos / al menos uno | BER previa | Cobertura global | Canales sin BER |
|---|---:|---:|---:|---:|---:|---:|
| Referencia | 63/112 · 69/112 | 62/112 · 69/112 | 62/112 · 69/112 | 0/11 423 | 11 423/19 076 | 92/224 |
| Blando | 63/112 · 69/112 | 62/112 · 69/112 | 62/112 · 69/112 | 0/11 423 | 11 423/19 076 | 92/224 |
| Avanzado | 75/112 · 89/112 | 74/112 · 89/112 | 74/112 · 89/112 | 0/13 887 | 13 887/19 076 | 60/224 |

Los 32 mensajes adicionales coinciden con las referencias experimentales. Avanzado conservó los 131 mensajes recuperados previamente. Cada criterio registró tres borrados de preámbulo tolerados y un símbolo de datos inconcluso. En los ensayos con Hamming, los tres criterios obtuvieron BER posterior de 0/1824 y cobertura global posterior de 1824/2736. Se observaron cero ambigüedades en las 112 señales positivas por criterio. El check con dos tramas de distinto contenido verifica el rechazo por ambigüedad en modo manual.

| Escenario | Semillas y condiciones | Referencia y Blando · ambos / alguno | Avanzado · ambos / alguno |
|---|---|---:|---:|
| Reverberación histórica | 1447–1449, tres perfiles | 0/9 · 0/9 | 9/9 · 9/9 |
| Reverberación + 1870 Hz | 6203–6205, Original | 0/3 · 0/3 | 0/3 · 3/3, solo B |
| Reverberación + 1870 Hz | 6203–6205, Potenciado | 0/3 · 0/3 | 3/3 · 3/3 |
| Reverberación + 1897 Hz | 1447–1449, Equilibrado reforzado | 0/3 · 0/3 | 0/3 · 3/3, solo B |
| Reverberación + 1200 Hz | 1447–1449, Potenciado | 3/3 · 3/3 | 3/3 · 3/3 |
| Tono persistente de 1200 Hz | 1447–1449, tres perfiles | 3/9 · 9/9 | 3/9 · 9/9 |
| Ideal, blanco a 0 dB y murmullo a 0 dB | 1447–1449, tres perfiles, sin Hamming | 27/27 · 27/27 | 27/27 · 27/27 |
| Ideal desplazado 73 ms | 1447–1449, Equilibrado reforzado | 3/3 · 3/3 | 3/3 · 3/3 |
| Atenuación de 20 dB | 1447–1449, tres perfiles | 8/9 · 9/9 | 8/9 · 9/9 |
| Ideal y blanco a 0 dB con Hamming | 1447–1449, Original y Potenciado | 12/12 · 12/12 | 12/12 · 12/12 |
| Aula, con y sin Hamming | 1447–1449 y 3821–3823 | 0/21 · 0/21 | 0/21 · 0/21 |
| Reverberación variada | 7919–7920, tres perfiles | 6/6 · 6/6 | 6/6 · 6/6 |
| Reverberación + 1870 Hz | 7919–7920, Original | 0/2 · 0/2 | 0/2 · 2/2, solo B |
| Aula de evaluación | 7919–7920, Potenciado | 0/2 · 0/2 | 0/2 · 0/2 |

### Regresión de 57 ms

Original, semilla 1447, 48 kHz, sin Hamming, inicio de emisión a 37 ms, retardos de 35/80/140 ms y ganancias de 0,45/0,26/0,14. Referencia y Blando examinaron 410 posiciones, con cero marcadores exactos y sin BER observable. Avanzado usó 410 sondeos gruesos, 121 intermedios, 1820 verificaciones finas y 3430 ventanas Goertzel distintas calculadas, en 23 regiones a lo largo de la captura. La verificación de 57 ms pertenece a la celda 40–60 ms. Fue la única posición con marcador exacto y tuvo dos cabeceras aceptadas.

| Canal | Inicio efectivo | Correlación | Cobertura energética | Marcador y borrados | Texto y CRC | BER y cobertura del bloque |
|---|---:|---:|---:|---|---|---:|
| A | 57 ms | +0,789649 | 16/16 | `11010011`, 0 borrados | Hola, válido | 0/72 · 72/72 |
| B | 57 ms | +0,789650 | 16/16 | `11010011`, 0 borrados | Mundo, válido | 0/80 · 80/80 |

### Fallos restantes

- **Aula simulada.** Las 23 transmisiones carecieron de cabeceras aceptadas y de BER. Potenciado 1447 abrió 24 regiones y examinó 1944 posiciones finas. El mejor sondeo grueso de B, a 160 ms, obtuvo correlación +0,754 y cobertura 16/16, con cuatro borrados y marcador `110100??`. Original 3821 abrió 22 regiones y examinó 1302 posiciones finas. A 160 ms, A obtuvo +0,673 con cobertura 16/16, siete borrados y marcador `?10?0011`. El mejor máximo grueso global de B estaba ya dentro de los datos, a 3020 ms, con dos decisiones contrarias en el supuesto preámbulo. En un barrido posterior de B entre 97 y 217 ms a pasos de 1 ms, ambos casos tuvieron 0/121 marcadores exactos. A 157 ms, Potenciado 1447 alcanzó +0,8133, 16/16 de cobertura, tres borrados y marcador `110100??`. Original 3821 obtuvo +0,2708 con 9/16 ventanas con presencia, nueve borrados, una decisión contraria y marcador `??0?00??`.
- **Atenuación Original 1447.** Alineación válida en ambos canales. A conserva 71/72 decisiones comparadas, cero errores observados, un símbolo inconcluso y CRC sin comprobar. Los dos perfiles reforzados conservaron ambos mensajes en las tres semillas.
- **Interferencia en A.** Con 1200 Hz persistente, Original y Equilibrado reforzado validaron solo B. En la combinación de reverberación y tonos de 1870/1897 Hz, Avanzado recuperó B sin aceptar A en los casos indicados. La diferencia muestra asimetría energética y de predominancia según banda, perfil y fase de la interferencia.
- **Selección a partir de la cabecera.** Si un inicio común cumple el margen y el bloque completo resulta inconcluso, ese estado se conserva. La comprobación anterior se acota a bloques truncados. En esa recuperación, `Ranking` mantiene la clasificación previa del buscador y los campos por canal de `Acquisition` informan las posiciones efectivas.

## Controles negativos

Los controles del simulador suman 128 s de audio por criterio. Incluyen silencio, ruido blanco, murmullo, tonos aislados, portadoras persistentes, interferencias cercanas, impulsos y ruido con interferencias. Referencia y Blando examinaron 4496 posiciones por criterio. Avanzado hizo 4591 sondeos, tuvo cuatro máximos gruesos en total y cero regiones abiertas. Los tres obtuvieron cero marcadores exactos verificados, cero cabeceras aceptadas, cero bloques observados y cero mensajes validados.

El check añade 60,58 s de patrones parciales o incompatibles, alternancia persistente con y sin ruido y reflexiones, y cabeceras con borrados de más, bits contrarios o marcadores inconclusos. Avanzado hizo 16 961 evaluaciones y abrió 144 regiones, con 270 máximos A+B. Encontró 80 posiciones con marcador exacto en los casos de preámbulo incompatible y rechazó todas las cabeceras. Un control separado de 2,4 s con cabecera exacta y datos ausentes produjo dos cabeceras aceptadas y ningún mensaje validado. Estas duraciones acotan la evidencia de los controles.

## Rendimiento y uso

La comparación se toma en Release sobre las 112 transmisiones por criterio, después de precalentar las tres rutas. El cronómetro y el contador de asignaciones abarcan la recepción sobre las muestras ya degradadas.

| Criterio | Mediana | P90 | Bytes asignados por recepción, media | Posiciones |
|---|---:|---:|---:|---:|
| Referencia | 48,29 ms | 74,88 ms | 693 612 | 53 477 |
| Blando | 48,40 ms | 74,82 ms | 694 045 | 53 477 |
| Avanzado | 145,03 ms | 190,91 ms | 2 518 736 | 342 722 |

Avanzado acumuló 51 428 sondeos gruesos, 14 537 intermedios, 276 757 posiciones finas, 3107 regiones y 692 332 cálculos de ventana. Los costos observados incluyen ventanas y verificación de cabeceras dentro de datos que se parecen al patrón. En el caso prioritario, los tiempos de Referencia, Blando y Avanzado fueron 13,43, 13,27 y 69,50 ms.

En la entrega sintética de 5 ms, el primer presupuesto de búsqueda saturó la cola de 16 bloques al refinar una cabecera. Tras limitar el trabajo temporal y proteger el cursor durante el rearme, las dos variantes de Avanzado terminaron con cero bloques rechazados. La serie de ocho casos ocupó como máximo 7/16 bloques y conservó hasta 4800 muestras pendientes en la variante con ráfaga. En el ensayo FDM de carga, Referencia y Avanzado ocuparon 1/16 con Comparación concurrente, 480 muestras pendientes y 13 pares de Comparación completados durante cada entrega. En FDM a 5 ms sin esa carga, se observaron 2/16 en Referencia y 4/16 en Avanzado. La protección de sobrecarga sigue activa.

**Referencia queda predeterminado.** Avanzado es seleccionable en Receptor → Opciones y se aplica al sincronizar tramas, analizar WAV y capturas, decodificar durante captura, escuchar en continuo y medir en Análisis. La selección se fija para cada operación. Simulación permite comparar los tres criterios y conservar la comparación histórica de dos criterios. El aumento de costo y el margen por medir en distintos equipos justifican mantener la opción como experimental.

## Reproducción

Los checks se pueden ejecutar con el SDK .NET 10 en Windows. Las rutas de salida del ejemplo son locales. Configurar una carpeta temporal corta si `dotnet run --file` excede la longitud de ruta de Windows.

```powershell
dotnet build AcousticLink.slnx -p:NuGetAudit=false
dotnet run --file checks/VerifyAdvancedSynchronization.cs -p:NuGetAudit=false
dotnet run --file checks/VerifyAcousticSimulationWorkspace.cs -p:NuGetAudit=false -- test-results/renders
New-Item -ItemType Directory -Force test-results | Out-Null
dotnet run -c Release --file checks/RunAdvancedSynchronizationExperiment.cs -p:NuGetAudit=false -- test-results/etapa4.csv
$env:ACOUSTICLINK_ADVANCED_SYNC = '1'
$env:ACOUSTICLINK_SMALL_BLOCKS = '1'
dotnet run --file checks/VerifyContinuousPaced.cs -p:NuGetAudit=false
Remove-Item Env:ACOUSTICLINK_SMALL_BLOCKS
$env:ACOUSTICLINK_COMPARISON_LOAD = '1'
dotnet run --file checks/VerifyContinuousPaced.cs -p:NuGetAudit=false
Remove-Item Env:ACOUSTICLINK_COMPARISON_LOAD, Env:ACOUSTICLINK_ADVANCED_SYNC
```

La revisión WPF usó WAV de origen digital e inspeccionó Simulación a 1366 × 768, 1093 × 614 y 820 × 600. La revisión a 1093 × 614 representa el área lógica de 1366 × 768 con escalado de 125 %. Queda pendiente una prueba en un monitor configurado al DPI físico correspondiente.

La compilación final de `AcousticLink.slnx` aprobó con cero advertencias y errores. Pasaron los 57 programas `Verify*.cs`, incluidas integridad, robustez FDM, BFSK, Hamming, CRC, WAV, simulación, amplitudes, recepción incremental y escucha continua. La regresión final compiló los mismos programas contra una única compilación WPF para evitar rutas temporales largas y reutilizar el ensamblado. El programa temporizado se ejecutó en sus variantes de 5 ms y de carga de Comparación.

La revisión independiente de núcleo reprodujo pérdida de una trama después de alternancia con bloques de 50 ms, truncamiento por redondeo submilisegundo, asociación excesiva de A/B, nueva demodulación después de publicar una cabecera y selección común desfavorable con interferencia selectiva. Los cambios correspondientes ajustan el presupuesto a las muestras nuevas, conservan una alternativa anterior, limitan la asociación a un símbolo, publican el grupo estabilizado y permiten preferir el mejor reloj de cada canal. Los checks incluyen esos cinco casos. La revisión WPF corrigió el ajuste de texto en el inspector y la duplicación de inicio y borrados en Simulación.

## Próxima etapa

Para calibración, priorizar piso de ruido y energía de cada par de portadoras, desequilibrio 1200/1900 Hz frente a 3000/3700 Hz, y predominancia ante tonos cercanos a 1900 Hz. Aula Original B y la interferencia de 1200 Hz aíslan problemas diferentes. Conviene usar Aula Potenciado para estudiar predominancia y marcador cuando ya hay cobertura alta, y Reverberación + 1870/1897 Hz para estudiar selectividad de A. Mantener la reverberación histórica y los tonos persistentes como regresiones. Revisar primero con WAV reales y contrastar el efecto de la calibración antes de ensayar tolerancias adicionales de cabecera. La validación acústica entre notebooks sigue pendiente.
