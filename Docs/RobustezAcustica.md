# Robustez acústica FDM · Etapa 1

La [Etapa 4](SincronizacionAvanzada.md) agrega adquisición avanzada seleccionable sobre las reglas de cabecera de esta etapa. El caso histórico de reverberación se recupera digitalmente con un origen efectivo de 57 ms. La causa del incidente físico en el aula sigue abierta.

La [Etapa 5](CalibracionAdaptativa.md) permite comparar el detector fijo con dos modos calibrados por portadora sobre el mismo audio. Las reglas de aceptación de esta etapa se mantienen y los modos adaptativos requieren selección explícita.

## Observación e hipótesis

En un ensayo anterior entre dos equipos se recuperaron «Hola» y «Mundo» simultáneamente. En otro, con dos notebooks sobre mesas contiguas en un aula con 8–10 personas y murmullo bajo, el receptor no estableció sincronización. Faltan WAV, mediciones de SNR y trazas de ese segundo ensayo. Siguen abiertas las hipótesis de nivel de emisión bajo, ruido, símbolos inconclusos, respuesta desigual por banda, reverberación y procesamiento de audio en los dispositivos o Windows.

La auditoría del software confirmó que ambos perfiles originales tenían un pico nominal conjunto de 0,15 y que el receptor exigía 24 decisiones exactas. La comprobación se aplicaba al buscar y se repetía al recuperar la cabecera. Un símbolo inconcluso en el preámbulo invalidaba ese canal. La comparación estricta y tolerante sobre las mismas muestras sintéticas reproduce esa diferencia.

## Amplitud de emisión

| Perfil | A | B | Suma nominal |
| --- | ---: | ---: | ---: |
| Original (predeterminado) | 0,075 | 0,075 | 0,15 |
| Priorizar canal A | 0,10 | 0,05 | 0,15 |
| Equilibrado reforzado | 0,15 | 0,15 | 0,30 |
| Potenciado | 0,25 | 0,25 | 0,50 |
| Potenciado A | 0,30 | 0,15 | 0,45 |
| Potenciado B | 0,15 | 0,30 | 0,45 |

Los perfiles son ajustes digitales experimentales. Equilibrado reforzado duplica cada amplitud original y Potenciado la multiplica por 3,33 (unos 10,46 dB de amplitud digital). Las opciones A/B asignan dos tercios de la amplitud conjunta al canal elegido. Los valores se aplican antes de mezclar. Las senoides mantienen sus fases independientes y la envolvente de cada extremo. La suma de las amplitudes acota el valor absoluto de las muestras a 0,50, con margen respecto a escala completa. Un equipo puede distorsionar aun con ese margen digital.

El selector de Emisor y Panel general comparte la selección, que también aplica a tonos, secuencias y tramas de las pruebas técnicas. La API del mezclador conserva el rango histórico de 0 a 0,15 para el parámetro `amplitude`. Su máximo, también predeterminado, aplica el perfil a nivel nominal. Un valor inferior atenúa ambos canales en la misma proporción. La app entrega el buffer float32 a WASAPI. El WAV digital conserva las muestras del buffer disponible. El volumen del dispositivo y el comportamiento físico del parlante y micrófono son factores independientes.

La comparación digital BFSK/FDM aplica una ganancia común a la mezcla FDM para llevarla al RMS objetivo de 0,05 antes de añadir ruido, preservando el reparto A/B. El historial registra el perfil de origen y el RMS digital. En audio observado, Comparación parte de «No informado» y el RMS describe las muestras disponibles. El CSV mantiene sus columnas y registra las amplitudes declaradas. El WAV contiene muestras y formato de audio. Calibración conserva su prueba secuencial por frecuencia a amplitud digital 0,15, independiente del selector.

## Sincronización y diagnóstico

El criterio se aplica por canal. El marcador `11010011` requiere ocho decisiones exactas. En el preámbulo `1010101010101010`, se aceptan 16, 15 o 14 coincidencias concluyentes con 0, 1 o 2 borrados, respectivamente. Un tercer borrado, una decisión concluyente contraria o un marcador incompatible descartan ese canal en la posición evaluada. Se conservan la ventana central del detector, sus umbrales de energía y contraste y los pasos temporales de 20 ms y 1 ms.

El buscador evalúa primero el marcador. Dentro de un grupo temporal prefiere más canales aceptados y mayor contraste energético de los símbolos concluyentes. A igual contraste, prefiere menos borrados. Así, un borde de tono que vuelve concluyente una decisión no gana por sí solo si desplaza la trama. El análisis de una sola trama rechaza grupos separados como ambiguos. La escucha continua conserva el rearme que permite publicar tramas sucesivas. El constructor de `FdmFrameSynchronizer` permite seleccionar el criterio estricto para los checks.

El resultado de sincronización distingue grabación insuficiente, marcador incompatible, preámbulo incompatible o con exceso de borrados, grupos ambiguos y sincronización parcial/completa. En posiciones aceptadas, conserva cada decisión de cabecera como se observó y expone cuántos `?` toleró por canal. Los eventos de sesión muestran ese conteo y el CSV experimental conserva la cabecera observada. Los contadores del buscador describen posiciones evaluadas, posiciones con marcador exacto y aceptación por posición/canal, incluido el refinamiento. Una trama puede generar muchas posiciones aceptables.

La captura manual, importación WAV y análisis experimental emplean el mismo criterio que la búsqueda incremental y la escucha continua. El bloque sigue sujeto a longitud, Hamming y recuperación opcional cuando se habilitan, CRC-32 y UTF-8 estricto. Un canal puede entregar texto aunque el otro se descarte. Los borrados de cabecera quedan fuera del bloque protegido y de los denominadores de BER y cobertura.

## Evidencia digital

El check `dotnet run --file checks/VerifyFdmAcousticRobustness.cs` genera señales reproducibles de «Hola»/«Mundo», inspecciona las decisiones del detector en el inicio conocido y luego ejecuta la búsqueda sin referencia de texto. Usa 48 kHz y un inicio de 137 ms. El caso ruidoso añade ruido blanco uniforme con amplitud máxima de 0,035 y semilla 1447. El cuadro cuenta posiciones evaluadas sin deduplicar, incluyendo el refinamiento.

| Escenario | Posiciones con marcador exacto | Posiciones aceptadas | Cabeceras por posición/canal | Mensajes validados |
| --- | ---: | ---: | ---: | ---: |
| Un borrado por canal con ruido | 49 | 44 | 86 | 2 |
| Dos borrados por canal con ruido | 49 | 44 | 86 | 2 |
| Tres borrados por canal | 8 | 0 | 0 | 0 |
| Bit de preámbulo contrario | 8 | 0 | 0 | 0 |
| Marcador borrado o incorrecto, por caso | 4 | 0 | 0 | 0 |
| Silencio, ruido blanco sin trama (42, 123, 8001) y tonos sin trama, por caso | 0 | 0 | 0 | 0 |
| Solo un canal sincronizable, A o B | 49 | 44 | 44 | 1 |
| Cabeceras toleradas con ambos CRC incorrectos | 49 | 44 | 88 | 0 |
| Dos tramas en análisis individual (ambiguo) | 16 | 5 | 9 | 0 |

Sobre los casos de uno y dos borrados, el modo estricto rechazó ambos canales. El check de amplitudes comprueba muestras y energía contra la referencia matemática, perfiles anteriores y nuevos, límite digital, exportación/importación float32, texto con y sin Hamming, perfil declarado en CSV y normalización RMS.

La primera revisión del núcleo reprodujo un desplazamiento temporal con solo los últimos 10 ms de un símbolo del preámbulo presentes. La regresión conserva un borrado por canal y recupera ambos textos completos con la clasificación corregida. El check también verifica captura controlada y WAV, bloques incrementales de 240 muestras, interrupción, cancelación y rearme continuo sin duplicados.

La solución compiló con `dotnet build AcousticLink.slnx --no-restore -p:NuGetAudit=false`, con cero advertencias y errores. Aprobaron los 52 programas de `checks/` ejecutados con `dotnet run --file`. La revisión WPF observó el selector y texto auxiliar en 1366 × 768, 1093 × 614 como equivalente lógico del 125 %, y 820 × 600 con desplazamiento. La prueba técnica muestra el perfil activo. En Comparación FDM observada se puede declarar el perfil o dejarlo sin informar.

`VerifyContinuousPaced` completó sus escenarios sintéticos de 100 ms y la variante con `ACOUSTICLINK_SMALL_BLOCKS=1`. A 5 ms se observaron cero bloques rechazados, con un máximo de 4/16 en cola en los escenarios regulares y 5/16 durante las ráfagas. Los mensajes y transmisiones consecutivas esperadas se validaron por CRC en las corridas de ese check.

## Primera prueba física futura

Usar FDM con «Hola»/«Mundo», captura de 20 s y los mismos dispositivos, posiciones y configuración de sonido. Empezar con Original como control y repetir con Equilibrado reforzado a igual volumen y ganancia. Usar Hamming desactivado en ambos equipos para aislar la adquisición. Si un canal queda sistemáticamente rezagado, medir primero las cuatro bandas con Calibración y ensayar el perfil que favorezca ese canal. Introducir Potenciado gradualmente y registrar cualquier cambio de volumen, ganancia o procesamiento de audio.

Conservar WAV, duración de captura, distancia, equipos, configuración de audio, perfil, pico/RMS, estado de sincronización, borrados por canal y CRC. Hacer repeticiones en ambiente controlado y en el aula. Un WAV permite repetir el análisis estricto y tolerante sobre la misma recepción. El ensayo físico de esta etapa queda pendiente. Los resultados digitales no permiten establecer la causa del incidente ni estimar la mejora acústica.

## Continuación con la Etapa 2

El [simulador de canal](SimulacionCanalAcustico.md) usa el receptor de esta etapa con señales digitales reproducibles. Su línea base conserva la referencia, las perturbaciones y las diferencias entre sincronización, BER, CRC y texto. El escenario Aula simulada aporta una hipótesis para ensayar algoritmos. La causa del fallo observado en el aula real sigue indeterminada. Se mantienen los ensayos físicos anteriores y el plan de medición con dispositivos.

## Continuación con la Etapa 3

La [evidencia blanda por símbolo](DeteccionBlanda.md) conserva el criterio tolerante de la Etapa 1 como referencia. El refinamiento experimental usa el soporte de los mismos borrados con energía válida dentro de un paso fino. El check conserva el caso con 10 ms residuales y agrega la regresión de un WAV que termina exactamente al final de la trama.
