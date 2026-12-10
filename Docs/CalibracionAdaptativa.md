# Calibración acústica adaptativa · Etapa 5

## Punto de partida

Calibración ya medía el ruido con el promedio de ventanas completas de 100 ms. Localizaba una secuencia de tonos conocidos con una búsqueda a pasos de 100 ms y contraste mínimo de 4 frente a ruido, portadoras rivales y guarda. Presentaba RMS, pico, dBFS, posible saturación y una SNR por portadora condicionada a la comparabilidad de las fuentes. La referencia y el ensayo vivían en memoria. Receptor y Simulación instanciaban sus detectores por separado.

Se conserva la secuencia de 0,8 s por tono con 0,2 s de guarda, amplitud digital 0,15 y la envolvente de `BfskToneGenerator`. Se genera a 48 kHz. BFSK emite 1200 y 1900 Hz. FDM añade 3000 y 3700 Hz. La entrada usa la tasa efectiva del micrófono o del WAV mono float32. Cada Goertzel quita la media y calcula potencia digital `2|X(f)|²/N²`. El detector FDM fijo acepta desde 40 ms y exige al menos `9e-6` y predominancia 4:1. El BFSK fijo exige 40 ms, RMS AC de 0,003, al menos la mitad de la potencia AC concentrada en el tono dominante y predominancia 4:1. El símbolo dura 100 ms. La decisión categórica usa los 60 ms centrales y la puntuación de alineación también observa intervalos completos.

## Observaciones y perfil

`AdaptiveCalibration.MeasureNoise` usa entre 1 y 30 s de audio. Calibración ofrece capturas de 3, 5, 10 y 20 s, con 5 s como valor inicial. La simulación usa 4 s. Se analizan series de ventanas no solapadas de 60 ms y 100 ms. Cada serie conserva mediana, promedio, P90, desviación absoluta mediana (MAD), conteo y proporción de ventanas válidas. Se ignoran las colas incompletas. Si al menos dos muestras y el 0,1 % de una ventana alcanzan magnitud digital 0,999, se excluye esa ventana. Cada serie necesita 90 % de ventanas válidas. Una entrada física constante se invalida. El silencio digital se admite para controles. La concentración habitual de una portadora en al menos el 25 % de la potencia AC de la ventana se marca como posible interferencia persistente cuando alcanza el límite inferior de energía y se observa en al menos el 60 % de las ventanas válidas.

`MeasureTones` busca el inicio en pasos de 20 ms con audio observado. En cada intervalo espera encontrar energía útil en al menos cuatro de cinco ventanas de 100 ms separadas de las transiciones. Cada ventana debe superar por un factor de cuatro la guarda, la portadora rival más fuerte y el P90 de ruido de su portadora con un piso numérico de `7,5e-7`. La mediana útil debe llegar a `3e-6` y la MAD debe quedar dentro de la mitad de la mediana observada. La búsqueda prefiere la posición con más tonos identificables y luego mayor contraste agregado. La mediana de energía útil se aproxima como `max(Eobservada − medianaRuido, 0)`. La respuesta se expresa como energía útil dividida por `0,15²`. Es una estimación sobre energías digitales. Las interferencias coherentes pueden sumarse o cancelarse con el tono durante una ventana.

El perfil conserva procedencia, fecha, modalidad, tasa, dispositivo si está identificado, niveles, cantidad de ventanas, estadísticas por portadora y resultados de la búsqueda de tonos. La compensación necesita dos estimaciones válidas dentro de un mismo canal. Cuando faltan tonos, el modo completo puede usar solo ruido en ese canal. Si el ruido tampoco es utilizable para alguna de las dos portadoras se aplican los parámetros fijos en el canal afectado. BFSK usa el par de A. El perfil se comparte en memoria y la configuración se congela al iniciar una operación de recepción.

## Detección

| Modo | Presencia | Predominancia |
| --- | --- | --- |
| Fijo | Umbrales históricos del detector elegido | Energías originales, 4:1 |
| Adaptativo de ruido | Energía original de la portadora candidata frente al P90 de su frecuencia y ventana | Energías originales, 4:1 |
| Adaptativo completo | Mismo umbral original para la portadora candidata después de comparar energías ajustadas | `max(E − medianaRuido, 0) / ganancia`, 4:1 |

El umbral es `clamp(4 × P90, 3e-6, 0,05)`. El piso equivale a un tercio del histórico FDM, con una reducción máxima de unos 4,77 dB de potencia. Conserva una energía absoluta mínima aunque se mida silencio digital. El P90 penaliza ruido habitual variable y mantiene el umbral menos sensible que el promedio ante impulsos aislados. Si el margen requerido excede 0,05, se bloquea esa portadora y se informa el motivo. BFSK adaptativo mantiene la exigencia de concentración de potencia en su candidata.

Para el par de respuestas `R0` y `R1`, se divide la energía útil de cada portadora por `clamp(sqrt(Ri/Rj), 0,5, 2)`. La media geométrica del par se conserva y la ventaja relativa entre portadoras queda acotada a 4:1 en potencia. Las ganancias nunca se transfieren entre A y B. Aplicar esta ganancia no modifica la energía original que se compara con el piso. La evidencia sigue ofreciendo candidato, motivo, energía cruda, energía ajustada, umbral, contraste y decisión fija de referencia.

El contexto exige origen y tasa compatibles. Para captura se exige la misma identidad de entrada y formato. Para un WAV, la aplicación solicita que el usuario confirme condiciones comparables para ese archivo. Una calibración sintética se usa en Simulación. El detector recurre al modo fijo en ventanas de otras longitudes. La tolerancia de una muestra contempla redondeo de los límites. Referencia, Blando y Avanzado siguen siendo opciones independientes del detector. Las puntuaciones adaptativas usan la evidencia activa. FDM conserva preámbulo de 16 bits, hasta dos borrados, ninguna decisión concluyente contraria y marcador de ocho bits exacto. CRC, longitud, UTF-8 y Hamming conservan sus reglas.

## Uso

1. Abrir **Calibración**. Elegir BFSK o FDM y registrar las condiciones. Medir ruido sin emisiones deliberadas. Los flujos WAV y micrófono conservan su procedencia.
2. Con los mismos equipos, ganancia, volumen y posición, capturar la prueba de tonos conocida o importar su WAV. El perfil de ruido puede inspeccionarse y aplicarse antes de medir tonos.
3. Revisar por frecuencia el piso de ruido de 60 ms, energía observada, energía útil, respuesta, umbral, compensación y calidad. Aplicar el perfil y seleccionar Adaptativo de ruido o Adaptativo completo. Confirmar la configuración efectiva en **Receptor**.
4. Iniciar la recepción. Para un archivo WAV nuevo, confirmar sus condiciones en **Receptor → Inspector → Opciones**. El selector permite volver al detector fijo. Si cambian volumen, distancia, entorno o procesamiento, repetir la medida. La aplicación compara el identificador de entrada WASAPI, el formato de captura y la tasa efectiva. La comparabilidad de los demás factores depende del procedimiento.
5. Seleccionar un símbolo decodificado para examinar energías y decisiones. La exploración libre de muestras usa los detectores fijos de diagnóstico y el inspector identifica esa procedencia.

**Archivos de calibración** permite guardar y restaurar perfiles versionados y conservar por separado los WAV de ruido y tonos. Para reproducir un ensayo, consultá [Instrumentación experimental](InstrumentacionExperimental.md). Las energías por portadora expresan potencia digital.

## Experimento reproducible

`checks/RunAdaptiveCalibrationExperiment.cs` prepara realizaciones independientes y reproducibles para ambiente, tonos y transmisión. En escenarios SNR, el generador usa la potencia de señal simulada para fijar el nivel absoluto ambiental. Las observaciones de calibración reciben ese nivel RMS y semillas separadas. El estimador recibe únicamente muestras, la secuencia conocida y el formato. Los tres detectores reciben la misma transmisión degradada. La reconstrucción y el CRC se ejecutan antes de usar el texto esperado para evaluar BER, cobertura y correspondencia. Por la reutilización circular de un archivo de fondo, la comparación adaptativa excluye ruido WAV del simulador. Los WAV reales compatibles siguen admitidos en el flujo de Calibración.

```powershell
dotnet build checks/RunAdaptiveCalibrationExperiment.cs -c Release -o test-results/et5-experiment -p:NuGetAudit=false
dotnet test-results/et5-experiment/RunAdaptiveCalibrationExperiment.dll test-results/et5.csv
```

Se usan los escenarios históricos y semillas 1447–1449, 3821–3823, 6203–6205 y 7919–7920, según el caso. Las semillas 9323–9324 se reservaron antes de la ejecución final para blanco intenso, respuesta selectiva, Aula Potenciado y cambio ambiental. Referencia se prueba en una selección y también se ejecutan ensayos BFSK. El CSV experimental conserva los denominadores de BER por canal y diferencia BER ausente, sincronización y CRC. Las posiciones comparadas con origen conocido son diagnósticos posteriores a la recepción.

### Resultado pareado

Se completaron 108 comparaciones de tres modos en 45 configuraciones. Incluyen 82 transmisiones FDM con Avanzado, cuatro con Referencia, dos BFSK y 20 controles negativos. Los escenarios incluyen ideal, blanco a 0 dB, murmullo, atenuación de 20 dB con ruido fijo, respuesta por bandas y por portadora, reverberación, tonos a 1200, 1870 y 1897 Hz, Aula y cambios de condiciones. La matriz incluye Original, Equilibrado reforzado y Potenciado y ensayos con y sin Hamming.

| Avanzado, 82 transmisiones por modo | Fijo | Ruido | Completo |
| --- | ---: | ---: | ---: |
| Canales sincronizados A / B | 48 / 57 | 48 / 57 | 64 / 69 |
| Mensajes CRC válidos A / B | 47 / 56 | 47 / 56 | 54 / 58 |
| Transmisiones con ambos / al menos uno válido | 46 / 57 | 46 / 57 | 52 / 60 |
| BER previo, errores / comparados | 0 / 8926 | 0 / 8926 | 0 / 11 217 |
| Cobertura global previa, comparados / esperados | 8926 / 14 060 | 8926 / 14 060 | 11 217 / 14 060 |
| Canales sin BER previo | 59 | 59 | 31 |
| BER posterior a Hamming, errores / comparados | 0 / 1216 | 0 / 1216 | 0 / 1668 |
| Cobertura posterior, comparados / esperados | 1216 / 2128 | 1216 / 2128 | 1668 / 2128 |
| Canales sin BER posterior a Hamming | 12 | 12 | 6 |

Completo recuperó nueve mensajes adicionales y conservó los 103 válidos en Fijo. Cinco recuperaciones fueron de Aula Potenciado con Hamming, tres del canal A con reverberación y tono de 1870 Hz en Original (6203–6205), y una de atenuación Original con semilla 1447. En Potenciado a 1200 Hz los tres modos conservaron A y B en las tres transmisiones. Con 1897 Hz y Equilibrado reforzado, A quedó sin recuperación en las tres y B conservó las tres.

En las ocho transmisiones reservadas, el modo Completo sincronizó A/B en 8/8 frente a 6/6 y elevó la cobertura previa de 1139/1444 a 1424/1444. Los CRC se mantuvieron en A/B 6/5. En los cuatro ensayos FDM con Referencia, Completo sincronizó A/B en 4/4 y validó 3/3 frente a sincronización 2/2 y validez 1/2 en los otros modos. La cobertura previa pasó de 303/608 a 603/608 con cero errores sobre lo comparado. Los dos ensayos BFSK ideales con y sin Hamming validaron en los tres modos.

En 11 ensayos con calibración anterior a un cambio, los tres modos validaron A/B 8/10, con 1455/1672 bits cubiertos y cero errores comparados. Cuatro repeticiones pareadas con perfil actualizado sobre el mismo audio conservaron los resultados del perfil anterior por canal. Esta muestra acotada no determina cuánto dura un perfil físico.

En la atenuación Original, semilla 1447, el símbolo A56 conservó `E0=3,1052193e-6` y `E1=1,1868922e-5`. Completo usó medianas de ruido `6,1791169e-7` y `6,0720375e-7` y energías ajustadas `2,4344487e-6` y `1,1506242e-5`. El contraste pasó de +0,5853 a +0,6507 y el candidato 1 se hizo concluyente. El canal validó por CRC. Variar solo la ganancia en el diagnóstico posterior dejó el símbolo inconcluso. Restar el ruido con presencia adaptativa fue suficiente en esa ventana.

### Aula histórica

En las 23 transmisiones históricas, Fijo y Ruido quedaron sin sincronizar. Completo sincronizó A/B en 11/10 y validó 3/2, todos en Potenciado con Hamming. Dos transmisiones validaron ambos textos y tres validaron al menos uno. El BER previo fue 0/1789 con cobertura 1789/4180 y 25 canales sin BER. El BER posterior a Hamming fue 0/452, con cobertura 452/912 y seis canales sin BER posterior.

| Caso B, ventana diagnóstica a 157 ms | Modo | Correlación | Presencia | Borrados | Contrarios | Marcador |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| Potenciado 1447 | Fijo o Ruido | +0,8133 | 16/16 | 3 | 0 | `110100??` |
| Potenciado 1447 | Completo | +0,8380 | 16/16 | 0 | 0 | `11010011` |
| Original 3821 | Fijo | +0,2708 | 9/16 | 9 | 1 | `??0?00??` |
| Original 3821 | Ruido | +0,0550 | 1/16 | 15 | 0 | `????????` |
| Original 3821 | Completo | +0,0473 | 1/16 | 15 | 0 | `????????` |

En Potenciado 1447 sin Hamming, Completo encontró en el barrido posterior 16/121 posiciones aceptables para A y 12/121 para B frente a cero en los otros modos. La selección autónoma fue 143 ms para A y 149 ms para B. A comparó 70/72 bits y B 76/80, ambos con cero errores en los bits comparados y CRC sin evaluar por borrados. En Original 3821, los modos adaptativos convirtieron la decisión contraria de B en borrado, con pérdida de cobertura y cero cabeceras aceptables. A tampoco sincronizó. En las dos semillas reservadas de Aula Potenciado, Completo sincronizó ambos canales en ambas transmisiones, con 285/304 bits cubiertos y cero mensajes validados.

Al aislar componentes sobre las mismas ventanas a 157 ms, presencia adaptativa sola, presencia con sustracción, presencia con ganancia y ajuste combinado produjeron respectivamente 16, 16, 23 y 23 aciertos de cabecera de 24 en A de Potenciado 1447. En B produjeron 19, 19, 22 y 24. En Original 3821 dieron 10, 10, 8 y 8 en A y uno en B en cada variante. El ajuste favorece la predominancia en el primer caso. En el segundo, la presencia adaptativa limita primero las observaciones disponibles.

### Controles y rendimiento

Se probaron silencio, blanco, murmullo, portadoras persistentes, interferencias, alternancia incompatible, impulsos y perfiles contaminados, incompletos o con tono muy débil. Los checks adicionales verifican incompatibilidad de tasa, origen y dispositivo, y rechazo de CRC, UTF-8, longitud y marcador.

| 20 controles, 160 s por modo | Fijo | Ruido | Completo |
| --- | ---: | ---: | ---: |
| Posiciones evaluadas | 16 851 | 16 822 | 16 822 |
| Regiones refinadas | 2 | 2 | 2 |
| Posiciones con marcador exacto | 0 | 0 | 0 |
| Cabeceras aceptadas / bloques / mensajes falsos | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 |

En Release y con el mismo sincronizador Avanzado, las medianas de recepción fueron 149,25 ms para Fijo, 151,11 ms para Ruido y 156,55 ms para Completo. P90 fue 204,31, 203,63 y 205,74 ms, respectivamente. El promedio de memoria asignada fue 2,48, 3,93 y 4,61 MB por recepción. El costo de generar y estimar un perfil fue 18,29 ms de mediana y 42,38 ms de P90 en 82 transmisiones. Las diferencias de memoria incluyen la evidencia diagnóstica y el efecto de las decisiones sobre el trabajo de búsqueda. Son medidas locales en audio digital.

La entrega completó todos los mensajes esperados, sin bloques rechazados, en sus cinco ejecuciones (100 ms con los valores iniciales y 5 ms con Fijo y Completo, cada uno con y sin carga concurrente de Comparación). A 5 ms en Completo, con capacidad de 16 bloques, el máximo fue 8 bloques en la variante sin carga y 5 en la variante con Comparación. Los casos bajo carga concurrente de esa variante llegaron a 4. El check verificó evidencia adaptativa también en las tramas sucesivas.

## Reproducir la verificación

```powershell
dotnet build AcousticLink.slnx -p:NuGetAudit=false
dotnet run --file checks/VerifyAdaptiveCalibration.cs -p:UseAppHost=false -p:NuGetAudit=false
dotnet run --file checks/VerifyAcousticSimulation.cs -p:UseAppHost=false -p:NuGetAudit=false
dotnet run --file checks/VerifyCalibrationWorkspace.cs -p:UseAppHost=false -p:NuGetAudit=false -- test-results/calibracion
dotnet run --file checks/VerifyAcousticSimulationWorkspace.cs -p:UseAppHost=false -p:NuGetAudit=false -- test-results/simulacion
```

`VerifyContinuousPaced.cs` inyecta audio digital en el worker, con bloques de 100 ms de forma predeterminada. `ACOUSTICLINK_SMALL_BLOCKS=1` usa bloques de 5 ms y añade pausas y ráfagas. `ACOUSTICLINK_COMPARISON_LOAD=1` ejecuta la variante de 5 ms con trabajo concurrente de Comparación. `ACOUSTICLINK_ADVANCED_SYNC=1` elige Avanzado en FDM y `ACOUSTICLINK_ADAPTIVE=1` inyecta un perfil de prueba con calibración completa. El check comprueba que las tramas validadas en esa variante contienen evidencia adaptativa. Ambas variantes de 5 ms se ejecutan en procesos distintos.

Para las regresiones históricas se recompilaron y ejecutaron `RunAcousticSimulationBaseline.cs`, `RunSoftSymbolExperiment.cs` y `RunAdvancedSynchronizationExperiment.cs` en Release. Las 102 observaciones de la primera matriz regeneraron el CSV con SHA-256 `424f9613f170027272178b710a48f48c667923a62cfa535d78e8cc5a21ec6cdf`. Las etapas 3 y 4 conservaron las 294 y 909 filas, respectivamente, al excluir `receptor_ms` y `receptor_bytes`. Los renders de 1366 × 768, 1093 × 614 y 820 × 600 reproducen tamaños lógicos con audio digital. El render a 1093 × 614 representa el espacio lógico equivalente al 125 %.

## Ensayo físico y siguiente etapa

Conservar Fijo y Referencia como comparación inicial en pruebas físicas. Capturar WAV con los dos equipos y repetir la misma transmisión sobre el archivo con un perfil de condiciones comparables. Separar el efecto de Avanzado y el de la calibración. Probar Hamming tras comprobar la adquisición. La calibración secuencial no mide la saturación de la mezcla simultánea, el AGC de cada dispositivo ni sus cambios de ganancia durante una trama.

Los tonos cercanos pero separables, como 1870 Hz frente a 1900 Hz, permiten estudiar selectividad de ventanas o filtros con WAV reales. Para 1897 Hz y para interferencias coincidentes con 1200 Hz o con otra portadora útil, un filtro por frecuencia puede atenuar también la señal deseada. Estos casos requieren caracterizar estabilidad, fase o fuentes de la interferencia antes de elegir un tratamiento. En Aula persisten ambigüedades por ecos y decisiones de marcador o datos. Conviene estudiar ventanas y temporización sobre las mismas capturas antes de cambiar la duración de símbolo de todo el protocolo. No se ha establecido un motivo para alterar el orden de las siguientes etapas.

La prueba adicional de borde continuo BFSK usó dos tramas Hamming separadas por 192 017 muestras y bloques variables a 48 kHz. Si la grabación termina exactamente al final de la segunda trama, Fijo y Completo seleccionaron 710 434 en vez de 710 417 como inicio y truncaron el segundo bloque. Con una cola de 50 ms, el check de recepción continua de esta etapa valida ambas tramas. El caso sin margen queda abierto como limitación temporal común.
