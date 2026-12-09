# Candidata de robustez acústica

Rama `release/acoustic-robustness` desde `58b588c`. La candidata reúne BFSK, FDM, perfiles de amplitud, sincronización Referencia, Blando y Avanzado, calibración compatible con la fuente, detección con ventanas de 40/60/80 %, perfiles temporales FDM de 100 y 200 ms, Hamming, recuperación de borrados, captura y escucha continua, diagnóstico, simulación y exportaciones.

| Configuración FDM | Símbolo | Amplitud | Sincronización | Detector solicitado | Ventana | Hamming y borrados |
| --- | ---: | --- | --- | --- | ---: | --- |
| Estándar | 100 ms | Original | Referencia | Fijo | 60 % | Desactivados |
| Equilibrado | 100 ms | Equilibrado reforzado | Avanzado | Completo compatible | 60 % | Activados |
| Máxima robustez | 200 ms | Potenciado | Avanzado | Completo compatible | 60 % | Activados |
| Personalizado | Selección manual | Selección manual | Selección manual | Selección manual | Selección manual | Selección manual |

BFSK conserva símbolos de 100 ms. La calibración se comprueba por origen, dispositivo y formato para micrófono, frecuencia de muestreo, perfil temporal y ventana. Completo puede volver a ruido o Fijo según la evidencia disponible. Consultá [Configuraciones FDM](ConfiguracionesFdm.md) para usar los presets.

## Matriz digital

Se emitieron «Sol» y «Mar» una vez por preset y canal. Se fijaron cinco escenarios y semillas antes de correr la matriz. El tono de 1897 Hz tiene amplitud 0,035 y se mantuvo activo durante toda la emisión. Los presets adaptativos observaron ruido y tonos con semillas distintas entre sí y de la transmisión. La comparación cambia combinaciones completas.

Cada celda indica canales sincronizados y validados por CRC, cobertura y tiempo de recepción. A y B indican los canales efectivamente recibidos. Hubo cero errores entre los bits comparables de las quince transmisiones. Las celdas sin sincronización quedaron con CRC y BER sin evaluar.

| Escenario y semilla | Estándar | Equilibrado | Máxima robustez |
| --- | --- | --- | --- |
| Ideal · 1447 | A+B · 128/128 · 48,2 ms | A+B · 224/224 · 204,3 ms | A+B · 224/224 · 446,3 ms |
| Atenuación con ruido fijo · 1448 | A+B · 128/128 · 81,8 ms | A+B · 224/224 · 215,7 ms | A+B · 224/224 · 413,5 ms |
| Reverberación · 1447 | — · 0/128 · 11,2 ms | A+B · 224/224 · 164,6 ms | A+B · 224/224 · 366,0 ms |
| Reverberación con 1897 Hz · 1447 | — · 0/128 · 12,0 ms | B · 112/224 · 163,7 ms | A+B · 224/224 · 364,5 ms |
| Aula simulada · 3821 | — · 0/128 · 9,2 ms | — · 0/224 · 49,9 ms | A+B · 224/224 · 381,3 ms |

| Configuración | CRC válidos | BER antes de Hamming | Cobertura global | Emisión por prueba | Rendimiento útil agregado |
| --- | ---: | ---: | ---: | ---: | ---: |
| Estándar | 4/10 | 0/256 | 256/640 | 8,8 s | 2,18 bit/s |
| Equilibrado | 7/10 | 0/784 | 784/1120 | 13,6 s | 2,47 bit/s |
| Máxima robustez | 10/10 | 0/1120 | 1120/1120 | 27,2 s | 1,76 bit/s |

El rendimiento divide los bits UTF-8 de los mensajes validados entre el tiempo total de emisión, incluyendo transmisiones sin CRC válido. Los seis controles negativos de silencio y alternancia dieron cero cabeceras y CRC válidos. Los tiempos corresponden a observaciones individuales en la máquina de desarrollo.

Para reproducir los recorridos y la matriz, ejecutá `dotnet run --file checks/RunReleaseCandidateAudit.cs -c Release`. Los argumentos `-- --solo-recorridos` o `-- --solo-matriz` permiten ejecutar cada parte.

## Verificación y límites

- Compilación Release sin advertencias ni errores. Los 63 programas `checks/Verify*.cs` aprobaron. La primera corrida detectó dos desajustes de los checks WPF con los controles de Etapa 10 y una invocación incorrecta del render de Panel general. Se corrigió el recorrido conservando las verificaciones.
- Aprobaron los recorridos BFSK y FDM de los tres presets y Personalizado. Se cruzaron vista previa, WAV mono float32, decodificación, CRC, diagnóstico y métricas. Los diálogos nativos de archivos se sustituyeron por llamadas a los servicios de archivo. Se revisaron los renders WPF de las seis secciones a 1366 × 768 y 820 × 600. En tamaño mínimo se necesitan desplazamientos para consultar controles secundarios.
- Los ensayos con duración o Hamming discordantes quedaron sin CRC válido. Ante una discordancia de modalidad, A puede interoperar y validarse legítimamente. B no aparece en BFSK. El diagnóstico recomienda comprobar manualmente los parámetros compartidos.
- FDM Robusto con Hamming alcanza 41,2 s de emisión para dos mensajes de ocho bytes. Se comprobó fin exacto y recepción continua con B retrasado 80 ms, así como truncamiento exclusivo de B. El búfer de entrada continuo está acotado a 60 s con Robusto. En una prueba manual con prefijo de 1777 muestras, el refinamiento Avanzado estimó un comienzo 49 muestras anterior al real. Cortar una muestra final conservó el CRC, mientras que cortar un símbolo produjo truncamiento. El CRC confirma los bits reconstruidos y el origen temporal sigue siendo una estimación.
- Pasó la entrega real en bloques digitales de 5 ms para BFSK y FDM base, con y sin Comparación concurrente. FDM Robusto máximo, Avanzado y Completo validó A y B en 8 240 bloques, con cero rechazos, cola máxima de seis bloques y 119 pares de Comparación procesados durante la entrega. Para reproducir esta prueba, ejecutá `VerifyContinuousPaced.cs` con `ACOUSTICLINK_ROBUST_FDM=1` y `ACOUSTICLINK_COMPARISON_LOAD=1`.
- Quedan pendientes el audio físico, el DPI físico, el comportamiento presencial de los dispositivos y el arranque en una segunda computadora.

## Distribución para el ensayo

En Windows x64 con el SDK de .NET 10, ejecutá estos comandos desde la raíz del repositorio.

```powershell
dotnet build -c Release
dotnet publish AcousticLink.App/AcousticLink.App.csproj -c Release --self-contained false -o "ruta-de-salida"
```

Copiá la carpeta completa a ambos equipos Windows con .NET Desktop Runtime 10 de la arquitectura correspondiente y ejecutá `AcousticLink.App.exe`. El ZIP local de la candidata se mantiene fuera de Git. La [guía de validación acústica](ValidacionAcusticaFinal.md) propone 12 emisiones FDM y un procedimiento reproducible de registro e interpretación.
