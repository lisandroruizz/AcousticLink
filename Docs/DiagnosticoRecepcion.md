# Evaluación de cabecera y diagnóstico de recepción · Etapas 8 y 9

## Comparación digital

El check reproduce tres pares con «Hola» y «Mundo», sincronización Avanzada, detector Completo, ventana central del 60 % y Hamming desactivado para observar los borrados del bloque. Estándar emite 10,4 s y Robusto 20,8 s. Cada par conserva las amplitudes, la frecuencia y fase de interferencia, las semillas, el RMS absoluto de ruido y los retardos físicos. En el primer caso un tono de 1897 Hz, amplitud 0,035 y fase 15°, se aplica desde 0 hasta 30 s. Así cubre toda la emisión de ambos perfiles. El ruido continuo adicional es cero en ese caso y 0,05 RMS en Aula. La calibración procede de observaciones digitales separadas.

~~~powershell
dotnet run --file checks/RunHeaderEvidenceExperiment.cs -c Release -p:NuGetAudit=false
~~~

| Escenario | Estándar A / B | Robusto A / B | Cobertura previa Estándar → Robusto |
| --- | --- | --- | ---: |
| Reverberación + 1897 Hz continuo, semilla 1447 | Sin cabecera / CRC válido | CRC válido / CRC válido | 80/152 → 152/152 |
| Aula Potenciado, semilla 1447 | 2 / 4 inconclusos en datos | CRC válido / 1 inconcluso en datos | 146/152 → 151/152 |
| Aula Original, semilla 3821 | Sin cabecera / Sin cabecera | Sin cabecera / Sin cabecera | 0/152 → 0/152 |

Hubo cero errores en los bits comparables en los tres pares. Cuando el receptor careció de bits comparables, el BER quedó sin evaluar.

- **1897 Hz.** Estándar abrió regiones de refinamiento. En el mejor sondeo grueso de A hubo presencia en 16/16 símbolos del preámbulo, dos inconclusos y ningún contrario, con marcador «110100?1». A quedó sin cabecera aceptada. Robusto validó ambos canales cerca de 38 ms y conservó la recuperación incluso con interferencia durante toda la trama.
- **Aula Potenciado.** Ambos perfiles adquirieron los dos canales. Los fallos restantes ocurrieron al reconstruir el bloque con inconclusos. En esos canales el CRC quedó sin comprobar.
- **Aula Original.** Ningún perfil abrió una región de refinamiento. En el origen digital conocido, 7/16 símbolos de A y 16/16 de B quedaron sin presencia en Estándar. En Robusto fueron 7/16 y 9/16. El marcador quedó incompleto en la lectura posterior de ambos perfiles. La adquisición ya tenía evidencia insuficiente antes del marcador.

El receptor sólo usa observaciones del audio. La lectura en el origen digital conocido se ejecuta después y sirve para explicar el experimento. Los sondeos gruesos se presentan como candidatos locales. La evidencia disponible favorece estudiar presencia, predominancia y reconstrucción antes de rediseñar la cabecera.

## Uso del diagnóstico

El inspector muestra el resultado por canal. En **Receptor → Inspector → Detalle → Global → Evidencia y acciones** se pueden consultar la evidencia, el detector solicitado, la aplicación según compatibilidad y las acciones sugeridas. Se conservan los detalles técnicos por canal, la cronología de sesión y las trazas de Hamming. El histórico continuo usa la configuración de la sesión que recibió el resultado. **Análisis → Resumen** muestra el mismo diagnóstico para su propia medición, junto a BER, cobertura y procedencia. Simulación conserva las opciones y los diagnósticos de cada ensayo en sus vistas y exportaciones existentes.

Las observaciones distinguen muestras nulas, cabecera ausente y evidencia local del preámbulo o marcador cuando Avanzado ofrece un sondeo. En bloques observados separan falta de presencia energética, falta de predominancia e inconclusos. Se informa CRC inválido, recepción parcial o validada y el final con trama incompleta. Un prefijo incremental todavía en curso conserva el estado de espera. Si faltan observaciones, el diagnóstico indica que la causa es indeterminada.

Las acciones son sugerencias de prueba. Para Hamming y el perfil temporal se debe coordinar Emisor y Receptor. Ninguna sugerencia modifica la sesión. Se conservaron el protocolo y los formatos de exportación.
