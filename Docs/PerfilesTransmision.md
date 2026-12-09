# Perfiles de transmisión FDM · Etapa 7

| Perfil | Símbolo | Ventanas centrales 40 %, 60 %, 80 % | Tasa bruta FDM | Trama máxima con Hamming |
| --- | ---: | --- | ---: | ---: |
| Estándar | 100 ms | 40, 60, 80 ms | 20 bit/s | 20,6 s |
| Robusto | 200 ms | 80, 120, 160 ms | 10 bit/s | 41,2 s |

Emisor y Receptor deben usar el mismo perfil. Estándar y la ventana central del 60 % son la configuración inicial. Los seis perfiles de amplitud son independientes. Análisis comparte la selección temporal con Receptor. Simulación guarda la duración en el JSON, y Comparación registra el perfil FDM de cada ensayo. BFSK conserva 100 ms. Comparación puede emparejar BFSK Estándar y FDM Robusto y señala la diferencia en duración de símbolo.

El sincronizador escala con el símbolo sus pasos y márgenes de búsqueda. En Robusto, Avanzado usa celdas de 40 ms y refinamiento de 2 ms. El refinamiento mide también el símbolo completo. La recepción Robusta conserva hasta 60 s de muestras. La selección habilita captura manual de 60 s y admite WAV mono float32 de esa duración. En escucha continua, el perfil se fija junto con las demás opciones al iniciar la sesión.

En **Calibración**, elegí FDM y el perfil temporal de Receptor antes de medir el ruido. La referencia registra la duración completa y la ventana central elegida. En Robusto, la secuencia dura 8 s, con 1,6 s de tono y 0,4 s de guarda por portadora. Así el estimador conserva cinco ventanas independientes de 200 ms, separadas de las transiciones. El ruido y la respuesta mantienen la escala de potencia, las reglas de presencia y la compensación. Un perfil temporal o una ventana central incompatibles activan la detección Fija.

## Comparación digital

```powershell
dotnet run --file checks/RunTransmissionProfileExperiment.cs -c Release -p:NuGetAudit=false
```

12 transmisiones y cuatro controles por perfil con Avanzado + Completo, ventana central del 60 %, textos «Hola» y «Mundo», y recuperación de borrados donde hay Hamming. Se conservaron amplitudes, semillas, retardos y duraciones de interferencia en milisegundos. En escenarios con SNR, se calculó una sola vez el RMS ambiental a partir de la potencia propagada de Estándar y se usó ese RMS para ambos perfiles. La calibración usa observaciones separadas de la transmisión, con semillas de ruido y tonos repetibles entre perfiles. Las señales de distinta duración no se igualaron por amplitud. El tiempo de procesamiento mide la recepción después de un calentamiento por perfil y con el orden de ejecución alternado.

| Métrica | Estándar | Robusto |
| --- | ---: | ---: |
| Sincronizados A/B | 8/9 | 9/9 |
| CRC válidos A/B | 7/8 | 9/8 |
| Símbolos inconclusos observados | 44 | 3 |
| BER previa, errores / comparados | 0/1480 | 0/1593 |
| Cobertura previa | 1480/2280 | 1593/2280 |
| BER posterior a Hamming, errores / comparados | 0/304 | 0/304 |
| Cobertura posterior a Hamming | 304/608 | 304/608 |
| Duración total emitida | 148,8 s | 297,6 s |
| Rendimiento útil recibido | 3,66 bit/s | 2,04 bit/s |
| Mediana de procesamiento | 154,5 ms | 341,7 ms |

El rendimiento divide los bits UTF-8 de los mensajes entregados correctamente entre la duración total de las emisiones, incluidas las que fallaron. Ideal, Reverberación y 1870 Hz validaron ambos canales con los dos perfiles. Robusto recuperó A con 1897 Hz y en Aula Potenciado 1447 sin Hamming. La interferencia de 1897 Hz duró 10,4 s en ambos casos, el doble de la fracción de trama que cubre en Robusto. Con Hamming en Aula Potenciado, los CRC ya validaban en Estándar y Robusto redujo los inconclusos de 22 a 1 en la semilla 1447. Aula Original 3821 y 11906 siguieron sin sincronizar. Las cuatro semillas reservadas dieron seis CRC válidos con cada perfil. Los cuatro controles por perfil dieron cero cabeceras aceptadas y cero falsas validaciones.

Usar Estándar como primera opción y probar Robusto si las pérdidas justifican duplicar el tiempo de emisión. Los datos de esta etapa no justifican cambiar la cabecera para resolver Aula Original. Si más adelante se requiere detección automática de perfil, hará falta evaluar un mecanismo explícito de identificación. Queda pendiente la validación con capturas acústicas.
