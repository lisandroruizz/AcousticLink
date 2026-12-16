# AcousticLink

Módem acústico digital para la transmisión de mensajes de texto entre computadoras mediante modulación BFSK y multiplexación por división de frecuencia FDM. Desarrollado como Trabajo Final Integrador de Comunicaciones.

[**Descargar AcousticLink para Windows x64**](https://github.com/lisandroruizz/AcousticLink/releases/download/v2.0.0/AcousticLink-v2.0.0-win-x64.zip) · [Manual de usuario](AcousticLink.App/Documentation/Manual_de_usuario_AcousticLink.pdf) · [Publicación oficial](https://github.com/lisandroruizz/AcousticLink/releases/tag/v2.0.0)

![Panel general de AcousticLink con el WAV digital de ejemplo y ambos canales validados](Docs/Imagenes/panel-general.png)

## Datos académicos

| | |
| --- | --- |
| Universidad | Universidad Tecnológica Nacional |
| Facultad | Facultad Regional Tucumán |
| Carrera | Ingeniería en Sistemas de Información |
| Asignatura y cátedra | Comunicaciones |
| Comisión y ciclo lectivo | 3K3 · 2026 |
| Integrantes | Lisandro Ruiz e Iriel Pérez Silva |

## Cómo funciona

El emisor convierte el texto a bytes UTF-8, construye una trama por canal y genera una señal de tonos. BFSK usa dos frecuencias para representar los bits del canal A (1200 y 1900 Hz). FDM agrega el canal B (3000 y 3700 Hz) para transmitir ambos mensajes simultáneamente.

El receptor toma muestras del micrófono o de un WAV. Con Goertzel estima la energía de cada tono y busca la cabecera de sincronización. El diagnóstico expone las decisiones e incertidumbres por símbolo. Con Hamming (7,4) activo puede corregir errores e intentar recuperar borrados. El CRC-32 verifica la integridad de cada bloque antes de publicar su mensaje.

```mermaid
flowchart LR
  T["Texto UTF-8"] --> F["Trama, CRC-32 y Hamming opcional"]
  F --> M["BFSK o FDM"]
  M --> A["Parlante y micrófono"]
  M --> W["Archivo WAV"]
  A --> D["Detección Goertzel y sincronización"]
  W --> D
  D --> R["Decodificación y comprobación CRC"]
  R --> V["Texto validado por canal"]
```

### Configuraciones FDM

| Preset | Símbolo | Ventana central | Amplitud del emisor | Sincronización | Detector solicitado | Hamming | Borrados |
| --- | ---: | ---: | --- | --- | --- | --- | --- |
| Estándar | 100 ms | 60 ms | Original | Referencia | Fijo | Inactivo | Inactivos |
| Equilibrado | 100 ms | 60 ms | Equilibrado reforzado | Avanzado | Completo | Activo | Activos |
| Máxima robustez | 200 ms | 120 ms | Potenciado | Avanzado | Completo | Activo | Activos |

La modalidad, la duración de símbolo y el uso de Hamming deben coincidir en el emisor y el receptor. La amplitud se ajusta en el emisor. El receptor configura localmente la ventana, la sincronización, la detección y los borrados. El diagnóstico informa el modo efectivo cuando la calibración disponible requiere usar otro criterio. [Detalle de los presets](Docs/ConfiguracionesFdm.md)

El programa admite captura manual, decodificación durante la captura, escucha continua con historial, perfiles de amplitud y calibración adaptativa con referencias persistentes. El panel de Análisis reúne visualización de símbolos y reconstrucción, BER y cobertura, comparación BFSK/FDM, simulación de canal y exportación de resultados en WAV, CSV o JSON según la herramienta.

<details>
<summary>Capturas de Emisor, Receptor, Análisis y otras vistas</summary>

Las pantallas con mensajes muestran pruebas digitales. La simulación y la calibración ilustran escenarios o referencias sintéticas.

![Emisor con dos mensajes de un byte](Docs/Imagenes/emisor.png)
![Receptor con H y M validados mediante CRC](Docs/Imagenes/receptor.png)
![Medición de un WAV digital con referencias conocidas](Docs/Imagenes/analisis.png)
![Resultados de Aula simulada](Docs/Imagenes/simulacion-canal.png)
![Calibración con referencia WAV sintética](Docs/Imagenes/calibracion.png)
![Acerca de con los créditos y la versión de la aplicación](Docs/Imagenes/acerca-de.png)

</details>

## Instalar y usar

1. Descargue y extraiga el ZIP completo en una carpeta nueva de **Windows x64**. La edición autocontenida incluye el entorno de ejecución de .NET 10.
2. Ejecute `AcousticLink.App.exe`. El PDF se puede consultar desde **Acerca de → Abrir manual de usuario**.
3. Para una primera prueba con una sola computadora, abra `Ejemplos/prueba-HM.wav` en **Receptor**, seleccione **FDM → Estándar** y pulse **Analizar grabación**. Debe obtener **H** en A y **M** en B con CRC válido. [WAV y procedimiento](Ejemplos/README.md)
4. Para transmitir por el aire con dos computadoras, seleccione el parlante y el micrófono predeterminados, acuerde los parámetros e inicie la captura antes de emitir. Use un volumen moderado al comenzar y revise el resultado por canal. [Manual de usuario](AcousticLink.App/Documentation/Manual_de_usuario_AcousticLink.pdf)

## Evidencia experimental

- **Prueba digital.** El WAV de ejemplo dura 7,2 s a 48 kHz y recupera las dos letras con CRC válido en FDM Estándar.
- **Simulación.** La candidata registró 4/10, 7/10 y 10/10 mensajes con CRC válido en su matriz digital para Estándar, Equilibrado y Máxima robustez, respectivamente. Los resultados corresponden a las condiciones y muestras de esa matriz. [Resultados de la candidata](Docs/InformeCandidata.md)
- **Ensayo físico documentado.** El informe registra una emisión en un aula vacía el 10 de diciembre de 2026 en la que se recuperaron **H** y **M** con CRC válido. Quedan por medir la repetibilidad, el alcance acústico y el efecto de la ocupación del aula. [Informe final](Docs/Informe_Final_AcousticLink.pdf)

## Compilar y verificar

El desarrollo requiere Windows x64 y el **SDK de .NET 10**. El proyecto usa C#, Windows Presentation Foundation (WPF), WPF UI y NAudio. El código separa generación y detección de señales, protocolo, audio, métricas experimentales y presentación WPF.

```powershell
dotnet build AcousticLink.slnx -c Release
dotnet run --file checks/VerifyAboutWorkspace.cs -c Release
dotnet run --file checks/VerifyReceptionPresets.cs -c Release
dotnet publish AcousticLink.App/AcousticLink.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -o artifacts/publish
```

Los programas `checks/Verify*.cs` se ejecutan individualmente con `dotnet run --file`. El manual se integra desde `AcousticLink.App/Documentation/Manual_de_usuario_AcousticLink.pdf`; para armar el ZIP se conserva la carpeta de publicación completa.

Durante el desarrollo se utilizó OpenAI Codex como herramienta de asistencia para la implementación, revisión y verificación del código fuente.

## Documentación

- [Manual de usuario](AcousticLink.App/Documentation/Manual_de_usuario_AcousticLink.pdf)
- [Informe final](Docs/Informe_Final_AcousticLink.pdf)
- [Instrumentación experimental](Docs/InstrumentacionExperimental.md)
- [Calibración acústica](Docs/AcousticCalibration.md)
- [Ejemplo WAV](Ejemplos/prueba-HM.wav)
- [Historial de cambios](CHANGELOG.md)
- [Publicación de la versión estable](https://github.com/lisandroruizz/AcousticLink/releases/tag/v2.0.0)
