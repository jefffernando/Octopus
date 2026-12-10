# Octopus

Una ventana flotante para seguir varias tareas a la vez en Windows. Agregá una tarea, dejá correr su reloj y recibí un aviso cuando llegue al tiempo que definiste.

**Portable · Windows x64 · C# / WPF / .NET 10 · MIT**

## Octopus Board · Tablero de equipo

La aplicación web compartida organiza responsables, sprints, agenda, foco y reglas. Funciona en Windows, macOS y Linux. Las asignaciones internas se guardan en el servidor y llegan a la bandeja personal. Cada tarea puede publicarse también en Azure DevOps mediante Azure CLI.

[Instalar, configurar y usar Octopus Board](docs/board.md)

## Siempre a mano

![Octopus en modo compacto, con tres tareas de ejemplo](docs/images/compact.png)

El modo compacto ocupa 320 px de ancho y ajusta su altura a las tareas: tres filas ocupan 320 × 158 px, antes del escalado de Windows. Muestra hasta seis filas y permite desplazarte por las restantes. Los controles de pausa y completar aparecen al pasar el mouse o usar el teclado.

![Vista completa con tareas simultáneas y línea de tiempo](docs/images/expanded.png)

Las capturas usan tareas ficticias.

## Qué hace

- Temporizadores independientes que pueden correr en paralelo.
- Línea de tiempo con los intervalos de cada tarea y sus pausas.
- Ventana arrastrable, siempre visible y con opacidad configurable entre 30 % y 100 %.
- Atajos globales configurables para mostrar la ventana y agregar tareas.
- Avisos de escritorio al alcanzar el umbral de cada tarea; se pueden posponer.
- Historial, reapertura de tareas y exportación a CSV.
- Guardado local automático con copia de seguridad. Sin cuentas ni servicio web.

## Usar la versión portable

1. Descargá el archivo `Octopus-portable-win-x64-<versión>.zip` de **Releases** cuando haya una versión publicada.
2. Extraé su contenido a una carpeta donde tengas permiso de escritura.
3. Abrí `Octopus.exe` y escribí una tarea. **Enter** inicia su reloj.

El ejecutable publicado incluye .NET: no requiere instalador, permisos de administrador ni instalar el runtime. Está pensado para Windows 10/11 de 64 bits (x64). No está firmado digitalmente; no se verificó en Windows ARM64 ni en una PC limpia.

| Acción | Atajo o control |
| --- | --- |
| Mostrar / ocultar | `Ctrl + Alt + Espacio` |
| Agregar una tarea desde cualquier app | `Ctrl + Alt + N` |
| Agregar dentro de Octopus | `Ctrl + N` o `+` |
| Ocultar | `Esc` o `×` |
| Mover la ventana | Arrastrar la cabecera |
| Volver a la vista completa | `↗` |
| Configuración en modo compacto | Clic derecho en la cabecera |
| Salir por completo | Clic derecho en el icono de la bandeja → Salir de Octopus |

En el modo compacto, `Esc` cierra primero el campo para agregar una tarea, conservando el borrador. Los atajos globales se pueden cambiar desde Configuración; Octopus avisa si otra aplicación ya los usa.

## Tiempos y notificaciones

El umbral inicial es de 20 minutos, configurable para tareas nuevas. Cada tarea conserva su propio umbral. Las pausas no cuentan para los avisos. Podés posponerlos 5, 10 o 15 minutos desde el menú de la tarea.

Las tareas en marcha cuentan el tiempo transcurrido incluso si cerrás la aplicación o suspendés el equipo. Pausalas antes si no querés contar ese tiempo. Los avisos requieren que Octopus esté abierto y pueden quedar silenciados por la configuración de notificaciones de Windows. Octopus no se inicia automáticamente con Windows.

Los tiempos de tareas superpuestas no equivalen a horas de trabajo consecutivas.

## Tus datos

La versión local permite traer tareas de Azure DevOps Services. Requiere Azure CLI para Windows con una sesión de `az login`. En **Configuración → Azure DevOps** ingresá la organización, el nombre del proyecto y la ruta de iteración completa (por ejemplo, `Mi proyecto\Equipo\Sprint 12`). Luego pulsá **Importar sprint**, o usá la misma opción en el menú contextual de la cabecera compacta.

La importación usa `az rest` y consulta los work items de tipo `Task` asignados a la identidad de esa sesión, en esa iteración exacta. Incluye todos los estados. Las nuevas tareas se agregan en pausa y conservan el ID de Azure. Podés repetir la importación para traer tareas nuevas. Las ya importadas conservan su título local, estado e historial.

En **Configuración → Flujos de trabajo** podés habilitar reglas para la organización y el proyecto elegidos. La plantilla activa una Task cuando iniciás su reloj, la resuelve cuando un PR vinculado se integra a `develop` y permite que QA elija la tarea y su sprint al recibir la release note. Podés cambiar los eventos, filtros, destinos y acciones. El flujo empieza desactivado. [Guía y referencia de reglas](docs/PORTABLE.md#flujo-de-azure-devops).

Las tareas y preferencias se guardan en `EnCurso-datos/`, junto al ejecutable. Se mantiene ese nombre por compatibilidad con las primeras versiones de la aplicación. Si esa ubicación no permite escribir, se usa `%LOCALAPPDATA%\EnCurso` y se muestra un aviso. La ruta efectiva aparece en Configuración.

Para cambiar de PC, copiá el ejecutable y la carpeta de datos. Para actualizar, salí de Octopus desde la bandeja y sustituí el ejecutable, conservando la carpeta de datos. No edites los archivos de datos con Octopus abierto.

## Compilar y verificar

Requisitos de desarrollo: Windows x64, PowerShell y el SDK .NET indicado en [`global.json`](global.json). No hay paquetes de interfaz externos.

Desde la raíz del repositorio:

```powershell
.\scripts\Build.ps1
```

El script publica el ejecutable autocontenido, ejecuta las pruebas de lógica y crea un ZIP portable con la licencia y los avisos del runtime. También genera un checksum SHA-256. Cada ejecución escribe en una carpeta nueva dentro de `artifacts/`.

Para ejecutar además las pruebas de interfaz en una sesión de escritorio de Windows:

```powershell
.\scripts\Build.ps1 -UiTests
```

Estas pruebas abren una ventana con datos ficticios aislados, ejercitan controles WPF y generan capturas. No reemplazan una prueba manual de arrastre con mouse ni de entrega de notificaciones por Windows. GitHub Actions ejecuta la compilación y las pruebas de lógica; las pruebas de escritorio son locales y opcionales.

Para desarrollar sin generar un paquete:

```powershell
dotnet run --project src/Octopus/Octopus.csproj
```

## Estructura

- `src/Octopus/`: aplicación WPF y pruebas incorporadas.
- `scripts/Build.ps1`: publicación, pruebas y empaquetado.
- `docs/`: guía portable y capturas de ejemplo.
- `.github/workflows/build.yml`: compilación y artefactos de CI.

## Licencia

El código de Octopus se distribuye bajo [MIT](LICENSE). Los componentes de .NET incluidos en el ejecutable conservan sus respectivas licencias; el paquete portable incluye sus avisos en `licenses/`. Ver [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
