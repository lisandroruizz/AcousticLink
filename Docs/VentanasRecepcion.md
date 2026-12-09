# Ventanas de recepción · Etapa 6

## Integración

BFSK y FDM analizan símbolos de 100 ms. La detección usaba el 20–80 % central del símbolo. La búsqueda de cabecera, el marcador y la correlación del preámbulo de Avanzado también usaban esos 60 ms. La puntuación temporal de alineación mide además el símbolo completo. Con las opciones de 40 ms y 80 ms, las decisiones usan respectivamente 30–70 % y 10–90 %. La puntuación con el símbolo completo conserva los 100 ms. A tasas donde 40 ms no equivalen a un número entero de muestras, se redondea hacia arriba para satisfacer el mínimo del detector.

En **Receptor → Inspector → Opciones → Ventana central** se selecciona 40, 60 u 80 ms. La elección se fija por sesión. Para usar Completo, elegir primero la ventana, medir o importar la referencia de ruido en **Calibración** y aplicar el perfil resultante. Las estadísticas de ruido se estiman en ventanas rectangulares de la duración elegida y de 100 ms. La respuesta por portadora conserva su estimación de 100 ms. Un perfil de otra duración recurre al detector Fijo y el estado identifica la incompatibilidad. Con WAV se mantiene la confirmación de que las condiciones son comparables.

**Simulación** ofrece la misma elección e incluye la ventana en el detalle y en la configuración exportada. Los JSON sin este campo usan 60 ms. El detector Fijo, el criterio Referencia y los 60 ms siguen como valores iniciales. El detector conserva la resta de media, la evaluación de Goertzel a la frecuencia nominal y la escala de potencia `2|X(f)|²/N²`. El cambio selecciona muestras dentro del símbolo y no requiere estado de filtro entre bloques.

## Comparación digital

```powershell
dotnet run --file checks/RunAudioWindowExperiment.cs -c Release -p:NuGetAudit=false
dotnet run --file checks/RunAudioWindowExperiment.cs -c Release -p:NuGetAudit=false -- Central40 Central80
```

La primera ejecución compara las tres ventanas en seis transmisiones de desarrollo. La segunda usa 12 transmisiones por ventana y cuatro controles de 8 s. Usa el simulador histórico, textos «Hola» y «Mundo» y Avanzado + Completo. Activa recuperación de borrados donde se usa Hamming. Verifica igualdad muestra por muestra de la señal recibida y genera ruido y tonos de calibración con semillas separadas de la transmisión. La ventana elegida afecta al estimador de ruido y a la recepción. El tiempo mide la recepción en Release, con un calentamiento por ventana y orden rotativo, excluyendo simulación, calibración y cálculo de métricas.

| Ventana | Sincronizados A/B | CRC válidos A/B | Símbolos inconclusos observados | Errores / bits comparados | Cobertura previa | Mediana de recepción |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 60 ms | 8/9 | 7/8 | 54 | 0/1470 | 1470/2280 | 151,8 ms |
| 40 ms | 9/9 | 8/8 | 59 | 0/1537 | 1537/2280 | 128,7 ms |
| 80 ms | 8/9 | 7/9 | 30 | 0/1494 | 1494/2280 | 156,0 ms |

Los inconclusos se cuentan en los bloques observados. La cobertura global también incluye los bits esperados de canales que quedaron sin sincronizar. Después de Hamming, las tres opciones dieron 0 errores en 304 bits comparados y cobertura de 304/608 en las transmisiones protegidas.

- Ideal, Reverberación 1447 y Reverberación con 1870 Hz validaron ambos canales con las tres ventanas. Se usaron 6203 y la semilla reservada 10615 para 1870 Hz.
- Con 1897 Hz, Equilibrado reforzado 1447, los 40 ms recuperaron el CRC de A y mantuvieron el de B. Con 60 y 80 ms solo se validó B.
- En Aula Potenciado 1447 con Hamming, las tres ventanas validaron los dos CRC. Los inconclusos A/B fueron 9/13, 15/12 y 10/4 con 60, 40 y 80 ms. Sin Hamming, 80 ms redujo los inconclusos de B de 4 a 0 y validó su CRC. A siguió sin validación con las tres ventanas.
- En Aula Original 3821, con y sin Hamming, ninguna ventana sincronizó. Ocurrió lo mismo para Original con Hamming y semilla reservada 10616. Las cuatro semillas reservadas dieron seis CRC válidos con cada ventana y cobertura previa 544/836, 550/836 y 558/836 con 60, 40 y 80 ms.
- Silencio, murmullo, tonos próximos y alternancia incompatible produjeron cero cabeceras aceptadas y cero falsas validaciones con las tres ventanas.

## Hann y filtrado

La respuesta de una ventana aislada se calculó a 48 kHz como `|Σ w[n] exp(j 2π Δf n/Fs) / Σ w[n]|²`. Con una separación de 30 Hz, la proyección relativa a la portadora fue −16,1, −19,7 y −18,0 dB en 40, 60 y 80 ms. Una Hann periódica de 60 ms dio −26,7 dB. Con 3 Hz de separación, los cuatro valores estuvieron entre −0,84 y −0,18 dB. El resultado describe la proyección de una componente estacionaria. Los ecos y las transiciones cambian la señal que entra en la ventana.

Hann tiene ganancia coherente de 0,5. Una integración requeriría quitar la media ponderada, normalizar la energía por `(Σ w)²` y estimar de nuevo las estadísticas de ruido con esa ponderación. Incluso tras compensar la ganancia coherente, un fondo blanco ideal da 1,5 veces la potencia media de ruido por estimación Goertzel respecto de una rectangular de igual longitud. En BFSK también habría que revisar el criterio de concentración respecto de la potencia AC. Los ensayos de recepción se limitaron a las rectangulares porque los casos de 1870 Hz ya validaron ambos canales y Hann ofrecía poca separación a 3 Hz.

Se descartó incorporar un filtro en esta etapa. Eliminar bajas frecuencias o energía lejos de las cuatro portadoras podría reducir la contribución al denominador de concentración de BFSK. En el experimento FDM la decisión compara las energías por par y ya resta la media por ventana. El caso de 1870 Hz era un candidato a un filtro de rechazo estrecho si la interferencia se conociera y fuera estable. Los dos ensayos con ese tono ya validaron ambos CRC. A 1897 Hz, una banda de rechazo más ancha perjudica más al tono útil de 1900 Hz y una más estrecha prolonga el transitorio. Una interferencia en la misma frecuencia que la portadora tampoco se separa por filtrado lineal. La evaluación de filtros fue analítica y se complementó con los resultados de las ventanas.

## Límite temporal conocido

Con dos tramas BFSK protegidas separadas por 192 017 muestras, a 48 kHz y con bloques variables, las tres ventanas validaron la primera trama. La segunda tenía inicio digital 710 417 y el receptor Fijo eligió 710 424. Con el búfer terminado en el último símbolo, el resultado fue truncado con las tres ventanas. Con 50 ms de cola se validaron ambas. El check conserva el caso como diagnóstico del refinamiento temporal de BFSK. Las pruebas de la etapa usan muestras digitales y WAV sintético.
