# Instrumentación experimental

## Medir la misma grabación

**Receptor → Analizar grabación** y **Análisis → Medir grabación** toman la misma configuración al comenzar. Incluye modalidad, perfil temporal, sincronización, ventana central, detector, calibración, Hamming y recuperación de borrados. Análisis muestra la configuración de la próxima medición arriba y conserva la de cada resultado en **Evidencia, acciones y procedencia**. Cambiar opciones afecta la próxima operación. **Exportar CSV** guarda los datos de la medición mostrada.

Los textos de referencia delimitan la comparación de BER y cobertura y la amplitud de emisión se declara manualmente. La sincronización, las decisiones, la reconstrucción del mensaje y su CRC proceden del receptor. Una referencia de longitud distinta no añade relleno al bloque recibido ni modifica su traza Hamming. El flujo **Análisis → Comparación** conserva su medición convencional con detector Fijo para ensayos comparativos.

## Conservar una calibración

En **Calibración → Archivos de calibración**, guardá el WAV de ruido, el WAV de tonos y el perfil JSON. El JSON versionado conserva la identidad, fecha, procedencia, dispositivo y formato de entrada cuando se conocen, condiciones declaradas, tasa, ventana, temporización y estadísticas por portadora. Incluye umbrales, bloqueos por ruido, compensación y validez de respuesta para cada portadora. El archivo se valida antes de restaurar el perfil.

Los WAV de entrada se guardan con el formato y las muestras de la captura. Si la entrada nativa difiere de WAV mono IEEE float32, el diálogo permite guardar además el WAV mono con las mismas muestras usadas por el estimador. Esa segunda opción reproduce el promedio de canales y la conversión propios de la captura, a la tasa efectiva y sin normalización ni remuestreo. El JSON contiene estadísticas; para exportar audio deben estar disponibles las muestras de la captura o importación original.

**Restaurar perfil** lo deja disponible para revisar y aplicar expresamente. Se mantienen las comprobaciones de origen, frecuencia de muestreo, dispositivo y formato para micrófono, ventana y perfil temporal. Cuando el perfil es de origen WAV, confirmá compatibilidad para el WAV de mensaje seleccionado en **Receptor → Inspector → Ajustes del receptor**. Un JSON de micrófono conserva su origen. Para calibrar un WAV con archivos del mismo ensayo, importá ruido y tonos como WAV, conservando modalidad, perfil temporal y ventana, y aplicá el perfil WAV resultante.

## Columnas de CSV

Las columnas previas conservan nombres, orden y separador. Se agregan campos al final. **Medición** y **Comparación** conservan punto y coma, y **Simulación** conserva coma. Un valor vacío indica información no disponible, no aplicable o sin evidencia registrada para esa fila.

- **Contexto** incluye preset seleccionado cuando consta, origen del audio, perfil temporal, símbolo en ms, ventana central en porcentaje y ms, criterio y detector solicitado. Hamming, recuperación y tasa se conservan en sus columnas existentes. La amplitud declarada es una entrada del ensayo.
- **Compatibilidad y evidencia** incluye ID de calibración candidata y efectiva, procedencia y detector observado en decisiones conservadas. Los bloques `central_*` y `simbolo_*` registran el modo efectivo por canal para ambas longitudes, motivo de respaldo, umbrales, factores aplicados a la energía y bloqueo por portadora. Estos campos describen la configuración compatible aunque no se haya validado una cabecera. En BFSK fijo se informa el RMS mínimo y la fracción de potencia AC, ya que el umbral tonal depende de la ventana observada.
- **Resultados** añade a Medición el texto validado, inicio del canal con cabecera validada, borrados de preámbulo FDM y símbolos inconclusos en el bloque conservado. Los campos BER y cobertura mantienen denominadores y conteos de bits erróneos, inconclusos y faltantes. Un BER cero con cobertura parcial puede coexistir con CRC sin comprobar. Comparación añade cobertura previa donde existen cabecera y bits esperados. Las filas agregadas dejan vacía la evidencia por portadora o canal.

## Reanalizar los WAV físicos existentes

1. Extraé el paquete Release de Windows x64 en una carpeta nueva. Con .NET Desktop Runtime 10 x64 instalado, ejecutá `AcousticLink.App.exe`.
2. En Receptor elegí FDM, símbolo de 100 ms, sincronización Avanzada, Fijo, Hamming y recuperación de borrados como en el ensayo original. Abrí el WAV de mensaje. Mantené el mismo archivo durante la comparación.
3. Seleccioná sucesivamente 40, 60 y 80 ms. Para cada ventana, ejecutá **Analizar grabación** en Receptor y **Medir grabación** en Análisis con referencias `Ho` y `Mu`. Compará estado, CRC y texto por canal. Exportá un CSV distinto por ventana.
4. Si guardaste WAV de ruido y tonos de las mismas condiciones, importalos en Calibración para cada ventana y aplicá el perfil WAV. Confirmá compatibilidad en Receptor para repetir con Ruido o Completo. Si solo conservaste el WAV de mensaje, podés documentar la comparación Fija sin reconstruir una calibración a partir del mensaje. Conservá los archivos originales y anotá el ID del perfil y las condiciones.

Las comprobaciones de esta corrección usaron señales digitales reproducibles. Un caso incorpora interferencia en los extremos de ciertos símbolos de B y valida ese canal solo con 40 ms en ambas vistas. El resultado sobre el WAV físico de 18,640 s queda pendiente de repetición manual.
