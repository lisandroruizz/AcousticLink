# Configuraciones preestablecidas FDM · Etapa 10

| Configuración | Perfil temporal | Amplitud del emisor | Sincronización | Detector solicitado | Ventana | Hamming | Recuperación de borrados |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Estándar | Estándar · 100 ms | Original | Referencia | Fijo | 60 % · 60 ms | Inactivo | Inactiva |
| Equilibrado | Estándar · 100 ms | Equilibrado reforzado | Avanzado | Completo | 60 % · 60 ms | Activo | Activa |
| Máxima robustez | Robusto · 200 ms | Potenciado | Avanzado | Completo | 60 % · 120 ms | Activo | Activa |

Estándar reproduce el arranque histórico. Equilibrado y Máxima robustez son combinaciones experimentales verificadas con muestras digitales. **Personalizado** conserva la edición individual. Si cambiás un parámetro del preset en su ámbito, la selección pasa a Personalizado y se mantiene ahí hasta elegir explícitamente una combinación.

## Procedimiento de uso

1. Elegí **FDM** y una configuración en **Emisor** y **Receptor → Inspector**. Los selectores son independientes. Verificá que la modalidad, el perfil temporal y Hamming coincidan en los equipos que intercambian el mensaje.
2. Consultá **Parámetros compartidos** para revisar duración y Hamming. Ajustá la amplitud sólo en Emisor. Sincronización, detector, ventana, calibración y recuperación de borrados corresponden al Receptor.
3. Si solicitás Completo, revisá el detector efectivo. Elegí una referencia compatible en **Calibración**. Si cambia el perfil temporal, la ventana o las condiciones, puede hacer falta medir de nuevo. Sin perfil compatible se aplica Fijo. Si el perfil sólo tiene ruido utilizable, puede aplicarse Adaptativo de ruido en el canal correspondiente. El WAV de una recepción requiere confirmar sus condiciones cuando corresponda.
4. Iniciá la operación con los parámetros elegidos. **Análisis → Medir grabación** toma la configuración completa del Receptor, incluida la ventana, detección efectiva y protección. Ingresá las referencias de medición y declará la amplitud cuando la conozcas. El diagnóstico y el CSV conservan la configuración de la operación. Consultá [Instrumentación experimental](InstrumentacionExperimental.md).
5. En **Simulación**, el selector aplica la combinación de Emisor y Receptor. Elegí el escenario por separado. Los resultados identifican la combinación por sus parámetros y el modo de detección efectivo. Para ensayar con ruido de fondo desde WAV, seleccioná Fijo. La calibración digital utiliza observaciones sintéticas separadas.

BFSK mantiene símbolos de 100 ms y sus opciones locales al alternar con FDM. Los presets FDM sólo aparecen en la modalidad correspondiente.

## Comprobación digital

Tres escenarios, con «Hola» y «Mundo», y una emisión por configuración y escenario. Los resultados indican cuántos canales validaron por CRC.

| Escenario | Estándar · 10,4 s | Equilibrado · 16,4 s | Máxima robustez · 32,8 s |
| --- | ---: | ---: | ---: |
| Ideal, semilla 1447 | 2/2 | 2/2 | 2/2 |
| Reverberación + 1870 Hz, semilla 6203 | 0/2 | 2/2 | 2/2 |
| Aula Potenciado, semilla 1447 | 0/2 | 0/2 | 2/2 |

En Aula se reutilizó el canal del escenario de Aula Potenciado. La amplitud de emisión fue la de cada configuración. En las filas 0/2 ningún canal sincronizó y el CRC quedó sin comprobar. Las combinaciones cambian varios parámetros a la vez, por lo que esta comparación estima el resultado conjunto.

~~~powershell
dotnet run --file checks/VerifyReceptionPresets.cs -c Release -p:NuGetAudit=false -- <carpeta-de-capturas>
~~~

Para repetir sólo el check de interfaz y los renders, añadir `--solo-interfaz` después de la carpeta. Las capturas usan WAV sintético y se comprobaron a 1366 × 768, 1093 × 614 como equivalente lógico al 125 % y al mínimo de 820 × 600. Al tamaño mínimo, el botón **Inspector** abre los ajustes de Receptor y los controles avanzados pueden requerir desplazamiento.
