# Detección blanda de símbolos · Etapa 3

La [Etapa 4](SincronizacionAvanzada.md) reutiliza la evidencia por símbolo para correlacionar el preámbulo completo y abrir refinamiento aunque el primer marcador sea inconcluso. La comparación histórica entre Referencia y Blando sigue disponible. Los resultados de este documento corresponden a la Etapa 3.

La [Etapa 5](CalibracionAdaptativa.md) permite aportar evidencia ajustada a partir de mediciones por portadora. La evidencia cruda sigue disponible junto con el contraste activo y la decisión fija de referencia.

## Auditoría previa

Goertzel evalúa la frecuencia nominal exacta con la tasa de la ventana, sin aproximarla a un bin. El detector comprueba que todas las muestras sean finitas, resta su media y usa una ventana rectangular. La energía de cada portadora es `2·|X(f)|²/N²`. Un seno de amplitud A produce aproximadamente A²/2. La escala compensa N. La fuga espectral y la mezcla de símbolos siguen dependiendo de la duración y los bordes de la ventana.

Ambos detectores exigían 40 ms y una razón configurable de predominancia, 4:1 de forma predeterminada. BFSK exige RMS sin continua ≥ 0,003 y que el pico tonal concentre al menos la mitad de la potencia de la ventana. FDM exige energía ≥ 9·10⁻⁶ en el tono más fuerte de cada par, independientemente del otro canal. Las tasas deben superar 3800 Hz en BFSK y 7400 Hz en FDM. Las ventanas demasiado cortas devuelven decisión inconclusa sin calcular energías. Silencio y ruido pueden dejar decisiones inconclusas. Las muestras finitas recortadas se analizan como llegan y su distorsión puede redistribuir energía.

El resultado incluía las dos energías, el bit convencional nullable y una explicación. FDM ya incluía diagnóstico de duración, energía y razón. Los decodificadores sitúan cada símbolo desde un origen común y usan su 60 % central. Estas observaciones registran los límites exactos de la ventana. La sincronización FDM busca primero un marcador exacto, luego aplica la tolerancia de preámbulo por canal. Ordena por canales aceptados, contraste medio de los símbolos concluyentes calculado sobre ventanas completas y, ante empate, menos borrados. La búsqueda gruesa y el refinamiento tienen pasos de 20 y 1 ms. El procesamiento incremental usa el mismo evaluador y reparte el refinamiento entre bloques. BFSK exige una cabecera exacta y usa su propio buscador. Los receptores y la comparación experimental consumen el bit categórico, incluidos los `?`, para Hamming, CRC y métricas.

## Observaciones y decisión

`BfskDetectionResult` sigue siendo la decisión compartida por BFSK y FDM. Conserva las energías, el bit convencional y el motivo. `ToneWindow` aporta tasa, cantidad de muestras y frecuencias. `BfskSymbolResult` aporta índice y posición de la ventana cuando hay un origen de secuencia. `Evidence` proyecta las energías existentes en un `SymbolEvidence` de valor inmutable sin repetir Goertzel. Para FDM, A usa 1200/1900 Hz y B 3000/3700 Hz por separado. BFSK usa 1200/1900 Hz.

- **Contraste** `(E1−E0)/(E1+E0)`. Se escala cada energía por el máximo antes de dividir para evitar pérdidas por subnormales o desbordamientos. Con dos ceros el contraste es cero. Con energía inválida queda ausente. Usar una rama explícita para el denominador cero equivale a usar ε = 0 sobre energías positivas, sin sesgo de escala. El contraste firmado describe el predominio relativo de un tono.
- **Candidato** 0 si E0 > E1, 1 si E1 > E0, ausente en empate o ante valores inválidos. La razón mayor/menor se omite si la energía menor es cero o el cociente resulta no finito. La suma queda ausente si es inválida o desborda.
- **Presencia de señal** conserva los requisitos del detector. FDM exige el piso del tono de mayor energía por banda. BFSK combina RMS y concentración tonal. Un fragmento corto conserva el indicador «no evaluado». El soporte se calcula solo con energía aprobada y suma positiva finita. En FDM, un contraste alto y un tono interferente pueden coexistir. El signo y la magnitud del contraste carecen de interpretación probabilística.
- **Soporte de preámbulo** `(bit esperado = 1 ? +1 : −1) · contraste`. Un valor positivo favorece el bit conocido del protocolo y uno negativo favorece el opuesto. Una ventana con evidencia energética insuficiente carece de soporte. El bit candidato de un símbolo `?` queda disponible para inspección. Su almacenamiento no altera el texto, la cobertura o la BER.

Las muestras no finitas se rechazan en la entrada. Goertzel conserva el recorte a cero del residuo de redondeo en magnitud cuadrada. La capa de evidencia ignora entradas no finitas y negativas. La normalización de potencia Goertzel ya existía, y las reglas de decisión, reconstrucción Hamming, CRC y UTF-8 se conservan. El inspector muestra ambas frecuencias y energías, el bit convencional, el candidato con su contraste, la energía suficiente y el motivo. Un fragmento sin cálculo muestra el estado correspondiente.

## Clasificación FDM

La referencia sigue como predeterminada. Admite 14–16 coincidencias concluyentes de preámbulo, hasta dos borrados, cero decisiones contrarias y marcador exacto. El modo estricto histórico admite cero borrados. Ambos canales se evalúan de manera independiente. Una búsqueda individual sigue rechazando varios grupos temporales separados. BFSK conserva su sincronización convencional.

El modo **blando experimental** conserva la búsqueda gruesa, agrupación y ganador convencional como ancla. Solo examina candidatas ya aceptadas en el refinamiento existente. Para adelantarse hasta un paso fino, debe conservar canales aceptados, índices de borrado por canal e índices de borrados con energía suficiente. El contraste de alineación puede caer a lo sumo 0,0001 y el soporte total de esos borrados debe mejorar. Con las mismas máscaras resulta equivalente comparar medias. Las observaciones con soporte negativo aportan con su signo. El ajuste hacia adelante queda excluido porque el buscador de cabecera desconoce si el último símbolo del bloque cabe en la observación. La posición retenida conserva sus decisiones categóricas y expone el contraste convencional, el soporte medio, su denominador y la posición de referencia sin hacer pasadas Goertzel adicionales.

Captura manual, WAV, incremental, decodificación en captura, escucha continua y Comparación consumen los mismos resultados de los detectores. El comparador blando se configura por instancia y Simulación de canal permite seleccionarlo. Los receptores incremental y continuo pueden recibir el mismo sincronizador junto con su decodificador. El refinamiento blando retiene solo las candidatas de ±20 ms del grupo vigente durante esa búsqueda. Siguen vigentes el procesamiento por bloques, cancelación, capacidad e historial acotados.

## Comparación digital reproducible

Ejecutar `dotnet run -p:NuGetAudit=false --file checks/RunSoftSymbolExperiment.cs`. Se puede agregar `-- <ruta.csv>` para exportar filas por canal con los mismos encabezados de la Etapa 2. El programa registra diagnósticos de contraste, sincronización y posición, métricas y tiempos en la salida de consola. Las 21 configuraciones generaron 63 pares y 126 observaciones de recepción. Cada par compartió el búfer exacto, «Hola»/«Mundo» salvo los controles, perfil, Hamming y semilla. Los escenarios iniciales y controles conservaron los parámetros de la [línea base](SimulacionCanalAcustico.md). El caso de desplazamiento adicional usa 73 ms con cola de 120 ms. Las semillas reservadas se ejecutaron con el criterio ya fijado.

Los valores de la tabla se observaron en ambos criterios. Las filas abreviadas con varios perfiles indican el mismo resultado para cada uno. Cada configuración incluye tres repeticiones. Las tripletas de cobertura muestran bits comparados, esperados de canales alineados y esperados globales. Un BER de `—` indica que no hubo bits comparables.

| Escenario y perfil | Semillas | Sinc. A/B | Válidos A/B | Ambos / alguno | BER antes | Cobertura | Canales sin BER | `?` de bloque alineado |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Ideal, Original | 1447–1449 | 3/3 | 3/3 | 3/3 | 0/456 | 456/456/456 | 0 | 0 |
| Blanco 0 dB, Equilibrado reforzado | 1447–1449 | 3/3 | 3/3 | 3/3 | 0/456 | 456/456/456 | 0 | 0 |
| Murmullo 0 dB, Potenciado | 1447–1449 | 3/3 | 3/3 | 3/3 | 0/456 | 456/456/456 | 0 | 0 |
| Atenuación 20 dB, Original | 1447–1449 | 3/3 | 2/3 | 2/3 | 0/455 | 455/456/456 | 0 | 1 |
| Atenuación 20 dB, Equilibrado reforzado y Potenciado | 1447–1449 | 3/3 | 3/3 | 3/3 | 0/456 | 456/456/456 | 0 | 0 |
| Interferencia 1200 Hz, Original | 1447–1449 | 0/3 | 0/3 | 0/3 | 0/240 | 240/240/456 | 3 | 0 |
| Interferencia 1200 Hz, Potenciado | 1447–1449 | 3/3 | 3/3 | 3/3 | 0/456 | 456/456/456 | 0 | 0 |
| Reverberación, Original | 1447–1449 | 0/0 | 0/0 | 0/0 | — | 0/0/456 | 6 | — |
| Aula simulada, Potenciado | 1447–1449 | 0/0 | 0/0 | 0/0 | — | 0/0/456 | 6 | — |
| Blanco 0 dB, Original, Hamming y recuperación | 1447–1449 | 3/3 | 3/3 | 3/3 | 0/798 | 798/798/798 | 0 | 0 |
| Desplazamiento 73 ms, Equilibrado reforzado | 1447–1449 | 3/3 | 3/3 | 3/3 | 0/456 | 456/456/456 | 0 | 0 |
| Aula simulada, Original y Potenciado | 3821–3823 | 0/0 | 0/0 | 0/0 | — | 0/0/456 | 6 | — |
| Reverberación + 1870 Hz, Original y Potenciado | 6203–6205 | 0/0 | 0/0 | 0/0 | — | 0/0/456 | 6 | — |

En los 48 ensayos con emisión, A/B sincronizaron 27/30 y validaron 26/30. En 26 ensayos validaron ambos canales y en 30 al menos uno. Antes de Hamming sumaron BER 0/4685, cobertura alineada 4685/4686 y global 4685/7638 (61,34 %), 39 canales sin BER y un símbolo inconcluso entre los bloques alineados. El único grupo protegido dio BER 0/456 y cobertura 456/456 tanto alineada como global después de Hamming. En la atenuación se estimaron inicios entre 35 y 39 ms frente a 37 ms reales. El caso de 73 ms coincidió en las tres semillas. Ningún par de la matriz cambió de posición con el criterio blando. Por eso la referencia sigue predeterminada.

Por criterio se examinaron 23 343 posiciones, incluidas 1114 con marcador exacto y 1014 con cabeceras aceptables. Las 57 cabeceras retenidas para recepción fueron exactas. En los 15 controles de 4,8 s (silencio, blanco fijo, murmullo fijo, tonos aislados y combinado), cada criterio examinó 1815 posiciones y registró cero marcadores exactos, posiciones aceptadas, sincronizaciones y mensajes con CRC válido. Tampoco hubo mensajes falsamente validados entre los ensayos con emisión. Los checks añadieron patrones contrarios al preámbulo, marcadores rechazados y corrupción de datos con cabecera válida.

El check con portadoras mezcladas en un símbolo del preámbulo sí ejercita el ajuste. El modo blando adelanta de 137 a 136 ms con un aumento del soporte de +0,30058 a +0,30541, conserva el `?` de A y valida ambos CRC. Al invertir la pendiente de la interferencia, el soporte favorece 138 ms. La revisión comprobó que ese origen truncaba B en un WAV sin cola. El límite hacia atrás conserva los dos CRC en la regresión de ese caso y conserva los borrados del caso histórico de los 10 ms residuales.

Se regeneraron las 102 observaciones de la Etapa 2 con `checks/RunAcousticSimulationBaseline.cs`. El CSV regenerado y el publicado tuvieron el mismo SHA-256, `424f9613f170027272178b710a48f48c667923a62cfa535d78e8cc5a21ec6cdf`.

### Atenuación Original, semilla 1447

El receptor eligió 39 ms para ambas cabeceras. El símbolo inconcluso de A fue el índice 56 del bloque, índice 80 de la trama, ambos base cero. Su ventana real fue `[386832, 389712)`, 2880 muestras a 48 kHz. E0 = 3,1052193·10⁻⁶ y E1 = 1,1868922·10⁻⁵. La energía superó el piso y la razón 3,822 quedó por debajo de 4. El candidato 1, contraste +0,5853, coincide con el bit de referencia consultado después de la recepción. A comparó 71/72 bits sin errores y el CRC quedó sin comprobar. B validó «Mundo». Se obtuvo evidencia útil para estudiar el símbolo aunque la decisión siga en `?`.

### Reverberación y Aula simulada

El receptor autónomo nunca obtuvo marcador exacto en la matriz de estos escenarios. Los datos siguientes provienen de sondeos posteriores que emplean el inicio sintético conocido. Cada fila resume las ventanas centrales del preámbulo. El soporte medio solo incluye las ventanas con energía válida.

| Escenario y semilla | Inicio impuesto | Canal | `?` / contrarios / sin energía | Soporte medio | Rango de E0+E1 | Marcador |
| --- | ---: | --- | ---: | ---: | ---: | --- |
| Reverberación Original, 1447 | 17 ms | A y B | 7/0/0 | +0,751 | 0,001753–0,004620 | `?10?00?1` |
| Reverberación Original, 1447 | 37 ms | A y B | 7/0/0 | +0,707 | 0,001305–0,005552 | `?10?00?1` |
| Reverberación Original, 1447 | 57 ms | A y B | 0/0/0 | +0,790 | 0,001102–0,006917 | `11010011` |
| Aula Potenciado, 1447 | 137 ms | A | 6/0/0 | +0,639 | 0,000304–0,002953 | `?10?00?1` |
| Aula Potenciado, 1447 | 137 ms | B | 5/0/0 | +0,727 | 0,000053–0,000376 | `?10?00?1` |
| Aula Potenciado, 1447 | 157 ms | A | 5/0/0 | +0,737 | 0,000267–0,003410 | `?10?00?1` |
| Aula Potenciado, 1447 | 157 ms | B | 3/0/0 | +0,813 | 0,000058–0,000417 | `110100??` |
| Aula Original, reservada 3821 | 137 ms | A | 6/0/0 | +0,635 | 0,000018–0,000315 | `?10?0011` |
| Aula Original, reservada 3821 | 137 ms | B | 6/3/4 | +0,227 | 0,000005–0,000053 | `??0?00??` |

En Reverberación, los ecos cruzan los límites de símbolo. Al mover la ventana central 20 ms se conservan energías suficientes y cambia el predominio durante las transiciones del patrón alternado. Un sondeo de 0 a 100 ms a paso de 1 ms encontró una sola posición con ambas cabeceras aceptables, a 57 ms. El decodificador con ese origen impuesto validó «Hola» y «Mundo» por CRC. La grilla gruesa de 20 ms nunca abre esa región para el refinamiento porque exige primero una cabecera aceptable. Con la interferencia reservada de 1870 Hz, Original a 57 ms conserva los siete borrados en A y marcador inconcluso, mientras B ya tiene preámbulo y marcador exactos. Potenciado en esa misma semilla tiene cabeceras exactas en ambos canales a 57 ms, pero el buscador autónomo vuelve a omitirla.

En Aula, adelantar o atrasar el punto de sondeo cambia energías, contrastes y decisiones de forma distinta por banda. A 157 ms, B Potenciado conserva soporte medio alto y el marcador tiene dos borrados. En la reserva Original, B combina energía débil con decisiones contrarias. El contraste medio por sí solo pierde información sobre cobertura y marcador. Estos sondeos describen la sensibilidad de las ventanas centrales a las transiciones y al desplazamiento. Las señales de esta matriz son sintéticas.

### Rendimiento y paso siguiente

En una corrida Debug de los 63 pares, solo la fase de recepción registró mediana/p90 de 52,74/281,00 ms en referencia y 52,47/282,75 ms en blando. La media de memoria administrada asignada por recepción fue 545 304 y 545 698 bytes, respectivamente (394 bytes adicionales). Se midió asignación en el hilo receptor, no memoria retenida. Los tiempos dependen de la máquina, compilación y orden de ejecución. La comparación mide el costo de clasificación dentro de esta etapa. Las dos rutas conservan las nuevas observaciones y reutilizan las energías de cada ventana.

Para la Etapa 4 quedan disponibles contraste firmado, candidato, energía por par, validez energética, motivo y ventana. El primer experimento puede correlacionar la cabecera conocida por canal sobre una malla temporal que deje pasar máximos locales con cobertura energética suficiente al refinamiento. Conviene analizar preámbulo y marcador por separado y conservar las reglas de longitud, CRC y ambigüedad al evaluar mensajes. Usar Reverberación y su máximo aislado en 57 ms como caso de adquisición, Aula como caso conjunto de adquisición y baja calidad de observaciones, los casos reservados con 1870 Hz para asimetría y los controles sin emisión para medir falsas detecciones. Quedan pendientes la correlación, las pruebas con WAV acústicos y la validación física.
