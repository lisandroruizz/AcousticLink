# AcousticLink

Módem acústico digital para la transmisión de mensajes de texto entre computadoras mediante modulación BFSK y multiplexación por división de frecuencia FDM.

## Trabajo Final Integrador

**Universidad Tecnológica Nacional · Facultad Regional Tucumán**

Ingeniería en Sistemas de Información

Cátedra de Comunicaciones · Comisión 3K3 · Ciclo lectivo 2026

**Integrantes**

- Lisandro Ruiz
- Iriel Pérez Silva

## Funciones

- Envío de texto por BFSK en un canal o por FDM en dos canales simultáneos. Hamming (7,4) es opcional y el receptor comprueba el CRC-32 por canal.
- Captura manual, decodificación durante la captura, escucha continua con historial e importación y exportación WAV.
- Configuraciones preestablecidas FDM, calibración adaptativa con perfiles JSON y conservación de las muestras de calibración.
- Medición experimental, comparación BFSK/FDM y simulación de canal con exportación de resultados. La [guía de instrumentación](Docs/InstrumentacionExperimental.md) describe la procedencia de las mediciones y cómo repetirlas.

## Instalar y ejecutar

Se requiere **Windows x64** y **.NET Desktop Runtime 10 x64**. La transmisión acústica requiere un parlante en el emisor y un micrófono en el receptor. El procesamiento de archivos WAV y la simulación pueden usarse sin esos dispositivos.

1. Extraiga el ZIP de la versión Release en una carpeta nueva.
2. Conserve juntos el ejecutable y el resto de los archivos extraídos.
3. Abra `AcousticLink.App.exe`. En **Acerca de** puede consultar la versión instalada y abrir el manual cuando esté incluido.

## Empaquetado y manual

La publicación requiere el SDK de .NET 10. Para producir una carpeta Release dependiente del entorno de escritorio de Windows x64, ejecute desde la raíz del repositorio:

```powershell
dotnet publish AcousticLink.App/AcousticLink.App.csproj -c Release -r win-x64 --self-contained false -o ruta-de-salida
```

Coloque el PDF definitivo en `AcousticLink.App/Documentation/Manual_de_usuario_AcousticLink.pdf` antes de publicar. La compilación y la publicación lo copian a `Documentation/Manual_de_usuario_AcousticLink.pdf` dentro del directorio que contiene el ejecutable. Incluya toda la carpeta publicada al armar el ZIP.

Mientras el PDF esté ausente, **Acerca de** muestra «Manual no disponible en esta instalación» y la aplicación se puede distribuir y ejecutar.

## Tecnologías

C#, .NET 10, Windows Presentation Foundation (WPF), WPF UI y NAudio.

Desarrollo asistido por OpenAI Codex.
