# Validación acústica de la versión candidata

La evidencia de esta candidata se obtuvo con audio digital, WAV sintético y entrega temporizada en software. Este procedimiento queda pendiente de ejecución entre equipos.

## Preparar los equipos

1. Usá dos computadoras Windows con la misma compilación Release y .NET Desktop Runtime 10 de la arquitectura correspondiente. Copiá la carpeta completa de la candidata a ambos equipos y ejecutá `AcousticLink.App.exe`.
2. En Windows, elegí el parlante y el micrófono que vas a usar como dispositivos predeterminados. Anotá sus nombres, frecuencia de muestreo informada, volumen, ganancia, distancia y posición. Mantené sin cambios los controles de mejora de audio o ganancia automática durante cada serie y registrá su estado.
3. Con una distancia inicial cercana, reproducí los tonos de prueba desde Emisor y comprobá en Receptor que aparezcan 1200 y 1900 Hz para A y 3000 y 3700 Hz para B. Comenzá con volumen moderado. Si el pico se aproxima al límite digital o hay distorsión, reducí la ganancia y repetí la comprobación.
4. Acordá **FDM, duración de símbolo y Hamming** en ambos equipos. La amplitud se elige en Emisor. Sincronización, detector, ventana, calibración y recuperación de borrados son opciones del Receptor.

## Calibración y captura

1. Para probar el detector Completo, elegí antes el perfil temporal y la ventana del Receptor. En **Calibración** seleccioná FDM, medí el ambiente con **Capturar referencia** y registrá la prueba de tonos desde el otro equipo en condiciones equivalentes. Usá **Aplicar completo** si hay referencias suficientes y verificá el modo efectivo por canal. Repetí la referencia al cambiar de 100 a 200 ms, de ventana, de dispositivo, de ganancia o de entorno.
2. Elegí el preset del ensayo en Emisor y Receptor. Seleccioná una captura que cubra toda la trama más un margen inicial y final. La trama FDM protegida más larga dura 20,6 s con Estándar y 41,2 s con Robusto. Usá 30 s y 60 s, respectivamente, si probás esos límites.
3. Iniciá la captura, dejá un breve margen y transmití una vez. Conservá el WAV mono float32 incluso si falla. En el archivo o planilla anotá fecha, ambiente, preset, parámetros efectivos, textos, dispositivos, distancia, posición, volumen y ganancia.
4. En **Análisis**, ingresá exactamente los textos emitidos, declará la amplitud y exportá el CSV. La medición usa los ajustes del Receptor, incluidos detector, ventana y Hamming. Para comparar Referencia, Blando y Avanzado, analizá el **mismo WAV** tres veces, cambiando solo el criterio. Si comparás con Completo, guardá e importá ruido y tonos como WAV y confirmá que las condiciones, el perfil temporal y la ventana sean compatibles. Consultá [Instrumentación experimental](InstrumentacionExperimental.md).

## Matriz física mínima

| Ambiente | Estándar | Equilibrado | Máxima robustez |
| --- | ---: | ---: | ---: |
| Silencioso | 2 emisiones | 2 emisiones | 2 emisiones |
| Murmullo a nivel estable | 2 emisiones | 2 emisiones | 2 emisiones |

Son 12 emisiones FDM. Usá los mismos mensajes breves en las dos bandas, por ejemplo «Sol» y «Mar». Mantené la distancia y el volumen del sistema; la amplitud digital varía según el preset. Registrá el tipo y la posición de la fuente de murmullo. Una prueba inicial BFSK y dos tramas BFSK consecutivas pueden servir para comprobar el canal A y la escucha continua antes de comenzar. Si queda tiempo, repetí una sola configuración con la trama FDM más larga y verificá el rearme.

## Lectura del resultado

- **Sincronización** identifica una cabecera aceptada para cada canal. Registrá A y B por separado.
- **CRC** valida la integridad del bloque reconstruido. Anotá si fue válido, inválido o quedó sin comprobar. Conservá el texto únicamente si se entregó validado y comparalo con la referencia.
- **BER** usa los bits comparables. **Cobertura** indica cuántos bits esperados llegaron a compararse. Un BER cero con cobertura incompleta puede coexistir con un CRC sin comprobar. Si no hubo alineación, registrá BER sin evaluar.
- Si falla, abrí **Receptor → Inspector → Detalle → Global**. Confirmá primero modalidad, duración y Hamming. Revisá qué detector se aplicó, si hubo señal útil, si se validó la cabecera, si se agotó el tiempo y dónde aparecen borrados. Guardá WAV, CSV y diagnóstico. Repetí cambiando una condición por vez para poder interpretar el efecto.
