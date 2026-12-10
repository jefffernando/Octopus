# Octopus Board

El tablero compartido funciona en un navegador de Windows, macOS o Linux. Una instancia administra cuentas, equipos, tareas, reglas y bandejas personales. La aplicación WPF de Windows sigue teniendo su propio almacenamiento.

## Usar la carpeta publicada

Instalá **ASP.NET Core Runtime 10** para tu plataforma. Extraé la carpeta completa y ejecutá `./start.ps1` en PowerShell para Windows o `bash ./start.sh` en la Terminal de macOS/Linux. El primer inicio pide usuario administrador y contraseña. Abrí **http://localhost:5080**. Cerrá el servidor con Ctrl+C. Si se interrumpió el primer inicio antes de crear la cuenta, usá `./start.ps1 -Bootstrap` o `bash ./start.sh --bootstrap`. Para ver el tablero de otra persona, iniciá la instancia una sola vez en el servidor compartido y abrí su URL HTTPS en cada dispositivo.

## Arrancar en la máquina local

Con el SDK de .NET 10 indicado en `global.json`, ejecutá desde la raíz del repositorio:

```sh
dotnet publish src/Octopus.Board -c Release -o artifacts/board
```

Para ejecutar la carpeta publicada en otra máquina instalá el **ASP.NET Core Runtime 10** para su sistema y arquitectura. Copiá la carpeta completa, incluidas las dependencias nativas y `wwwroot`. Los siguientes ejemplos crean la primera cuenta administradora. Usá una contraseña de 12 a 256 caracteres. Los datos se guardan fuera del programa. Abrí **http://localhost:5080**.

**Windows PowerShell 7**

```powershell
$env:OCTOPUS_DATA = Join-Path $env:LOCALAPPDATA 'Octopus\Board'
$env:OCTOPUS_ADMIN_LOGIN = 'admin'
$env:OCTOPUS_ADMIN_PASSWORD = Read-Host -MaskInput 'Contraseña inicial'
dotnet artifacts/board/Octopus.Board.dll --urls http://127.0.0.1:5080
```

**macOS o Linux, con Bash**

```bash
export OCTOPUS_DATA="$HOME/.local/share/octopus-board"
export OCTOPUS_ADMIN_LOGIN=admin
read -rsp 'Contraseña inicial: ' OCTOPUS_ADMIN_PASSWORD
echo
export OCTOPUS_ADMIN_PASSWORD
dotnet artifacts/board/Octopus.Board.dll --urls http://127.0.0.1:5080
```

Tras la primera ejecución, quitá `OCTOPUS_ADMIN_PASSWORD` de la configuración de arranque y de la sesión con `Remove-Item Env:OCTOPUS_ADMIN_PASSWORD` o `unset OCTOPUS_ADMIN_PASSWORD`. La cuenta y su hash ya están guardados. `OCTOPUS_ADMIN_NAME` personaliza el nombre inicial. Por defecto, el proceso usa el directorio de datos de aplicación del usuario. Usá siempre el mismo directorio al reiniciar.

## Crear el primer equipo

1. Iniciá sesión, elegí **Crear equipo** y nombrá el primer sprint. Para crear otro, elegí **Nuevo equipo** en el menú de tu cuenta.
2. En **Equipo → Agregar integrante**, indicá su usuario de acceso, nombre y rol. Entregale por un canal privado el código mostrado. Dura 24 horas y admite un único uso. La persona entra por **Tengo una invitación** y elige su contraseña. Para renovar una invitación pendiente, guardá de nuevo ese integrante. Una cuenta activa puede pertenecer a varios equipos.
3. En **Tablero**, elegí el sprint. Alterná entre las columnas y la lista con los controles de vista. **En foco** y **Bloqueadas** filtran las tareas del responsable seleccionado o de todo el equipo. Cada integrante tiene una columna, aunque tenga cero tareas. El botón **+** de su columna crea una tarea con esa persona preseleccionada. Dejá vacía **Publicar también en Azure DevOps** para crearla dentro de Octopus. La bandeja del responsable recibe la asignación incluso si su navegador está cerrado.
4. Abrí la tarea para cambiar responsable, prioridad, estimación, estado o motivo de bloqueo. Una edición concurrente solicita actualizar el tablero. La persona asignada puede iniciar o pausar el foco desde la tarjeta o el detalle. Iniciar otra tarea cierra su intervalo anterior, incluso entre equipos. Las completadas se consultan al pie del tablero.
5. **Agenda** ordena por foco actual y por prioridad o antigüedad, con jornadas desde las 09:00 UTC. Excluye el trabajo bloqueado. **Mi foco** muestra la cola personal. **Medición** combina la carga actual con foco y finalizaciones registrados en las ventanas UTC de 1, 7 o 30 días. Los intervalos se recortan en los límites del período. Las finalizaciones cuentan tareas distintas observadas al pasar a completadas.
6. En **Equipo**, los administradores ajustan bandas de antigüedad, capacidad diaria, orden y sprints. Pueden incorporar, cambiar el rol o quitar integrantes. Quitar acceso también detiene ese foco y deja sus tareas por asignar. Un equipo conserva como mínimo un administrador. El administrador de la instancia crea equipos, y las autorizaciones de lectura y edición se comprueban por equipo.

## Azure DevOps, opcional

Instalá **Azure CLI** y su extensión `azure-devops` bajo la identidad que ejecuta el servidor. En una máquina de desarrollo, esa identidad puede ejecutar `az extension add --name azure-devops` y `az login`. Para una instalación atendida por un servicio usá su identidad dedicada, un directorio persistente `AZURE_CONFIG_DIR` y el mecanismo de autenticación admitido por la extensión. Si usás `AZURE_DEVOPS_EXT_PAT`, inyectalo mediante el gestor de secretos del servicio. La identidad necesita lectura de equipos, iteraciones y tareas, y permiso para crear o actualizar las tareas que se decida publicar. La CLI se ejecuta en el **servidor**. Linux/macOS resuelven `az` desde PATH. Windows admite `az.exe` y el Python incluido en el MSI oficial.

El administrador de la instancia, con rol administrador en ese equipo, autoriza su destino de Azure. Los administradores de equipo pueden editar la planificación y sincronizar el destino aprobado. Tras actualizar una base anterior a la aprobación por instancia, el administrador de la instancia debe guardar explícitamente el destino de cada equipo. Configurá **Equipo → Editar configuración** con organización (`https://dev.azure.com/mi-organizacion`), **nombre** del proyecto, equipo y ruta de área, por ejemplo `Proyecto\Equipo`. En cada integrante, la identidad Azure debe coincidir con el `uniqueName` del directorio. Un sprint local puede llevar una ruta de iteración de Azure, por ejemplo `Proyecto\Sprint 12`.

**Sincronizar integrantes, sprints y tareas** lee la plantilla completa del equipo, sus iteraciones y los work items de tipo **Task** del área exacta configurada y esas iteraciones. Incorpora las tareas de integrantes mapeados y las que estén sin asignar. Las consultas agrupan iteraciones y los elementos se identifican por instancia, proyecto, equipo local e ID remoto. Se conservan las columnas de personas sin carga. Las identidades importadas quedan pendientes de vinculación hasta que un administrador les asigne un usuario. La sincronización es explícita. Los elementos ausentes en una lectura posterior conservan su historial local.

En nuevas tareas importadas, Octopus interpreta los estados habituales abiertos, activos, bloqueados y terminados, limita la prioridad a P1–P3 e inicia una estimación local de 60 minutos. Las siguientes lecturas actualizan título, responsable, prioridad, estado e iteración cuando el campo local aún coincide con la última lectura. Una edición local divergente se conserva. Al vincular una tarea ya publicada por Octopus, la primera sincronización toma una referencia remota para las lecturas posteriores. Una asignación nueva o modificada genera su aviso personal. Los cambios ordinarios del tablero se guardan localmente. El envío de estados hacia Azure requiere una regla configurada.

**Publicar también en Azure DevOps** conserva la tarea y registra la solicitud en la misma transacción. La solicitud captura juntos el título, la identidad Azure del responsable, la iteración y el destino aprobado al guardarla. Las ediciones posteriores del tablero conservan esa solicitud original. Antes de crear el work item, el servidor verifica área, iteración y pertenencia del responsable al equipo remoto. Las tareas internas jamás pasan por esa cola. Si faltan datos o la CLI devuelve un error durante la preparación, el detalle sigue disponible y el administrador puede corregir la configuración y elegir **Reintentar publicación**. El reintento previo al envío toma una solicitud completa nueva con el título, el responsable, el sprint y el destino actuales. Una solicitud puede tardar varios segundos en reflejarse en el tablero.

Si el servidor pierde la respuesta después de intentar publicar, la operación queda **Por confirmar**. **Comprobar vínculo** busca la marca única, comprueba proyecto, área del equipo, marca, identidad asignada e iteración originales, y enlaza el único resultado verificado. Cero o varios resultados conservan la incertidumbre. Las consultas de recuperación nunca vuelven a crear el work item. El detalle ofrece el ID y el enlace una vez confirmado. Si el administrador de instancia cambia el destino autorizado, las solicitudes anteriores conservan el destino original. Las consultas de recuperación y los cambios de estado sobre vínculos anteriores quedan bloqueados mientras ese destino no esté autorizado. Para conciliar una publicación dudosa, la instancia debe volver a autorizar el alcance original. Para instalaciones personalizadas, `OCTOPUS_AZ_EXECUTABLE` admite una ruta absoluta de confianza. `OCTOPUS_AZ_ENTRYPOINT` agrega un primer argumento fijo al ejecutable, usado por el adaptador de pruebas.

## Reglas, avisos e instalación

Los administradores pueden crear varias reglas para el mismo evento en **Reglas**. Elegí foco iniciado, cambio de prioridad o programación. Combiná prioridad y estado como condiciones. Las acciones disponibles son aviso personal, estado local, estado de Azure en tareas ya vinculadas o resumen personal programado. El texto de estado de Azure debe existir en el proceso del proyecto. Los cambios remotos se verifican contra el vínculo y tienen historial de estado. Una respuesta incierta se revisa en Azure. **Vista previa** muestra cuántas tareas coinciden sin aplicar la regla. **Historial de ejecución** conserva las últimas 100 ejecuciones en pantalla.

Para un resumen diario de lunes a viernes, elegí **Por horario**, **Lunes a viernes**, hora **UTC** y **Enviar resumen personal**. La instancia entrega cada resumen en la bandeja de la persona, también cuando no tenga trabajo coincidente. Una regla habilitada se ejecuta una vez en la fecha UTC elegible a partir de la hora configurada. Si el servidor vuelve más tarde ese día, entrega el resumen pendiente. Las fechas anteriores quedan fuera de la recuperación.

Abrí **Bandeja → Activar avisos** en cada dispositivo y concedé permiso al navegador. Se usa Web Push con VAPID y un service worker que consulta los avisos de la sesión y confirma cada visualización. Los datos del aviso se obtienen desde Octopus con la sesión del destinatario. La bandeja conserva la asignación si falla el proveedor. **Desactivar avisos**, cerrar sesión o cambiar de cuenta revoca la asociación del dispositivo. Si el permiso está bloqueado, revisá los permisos del sitio y las notificaciones del sistema operativo.

La instalación usa la opción **Instalar aplicación** del navegador compatible. Safari puede ofrecer **Añadir al Dock** y los navegadores sin instalación conservan acceso desde su pestaña. Se necesita HTTPS para Web Push salvo en localhost. Configurá `OCTOPUS_PUSH_SUBJECT=mailto:equipo@tu-dominio` con una dirección de contacto válida antes de habilitar los avisos. El host necesita salida HTTPS a los proveedores utilizados por los navegadores (FCM, Mozilla, Apple o Windows). Las sesiones caducan a los siete días, tras lo cual la persona vuelve a iniciar sesión y activa su dispositivo. Las escrituras requieren conexión al servidor.

## Servir al equipo por HTTPS

Alojá **una instancia** de Octopus detrás de un proxy inverso HTTPS con dominio y certificado válidos. Conservá la base SQLite en un volumen local persistente que admita bloqueo de archivos. Para una VM Linux, Windows Service mediante un supervisor o un servicio de contenedores con volumen persistente, arrancá `dotnet /ruta/a/Octopus.Board.dll` mediante el gestor de procesos de la plataforma con reinicio automático. Usá una cuenta de servicio dedicada y una ACL privada sobre la carpeta de datos. Configurá `OCTOPUS_HTTPS=1`, `OCTOPUS_DATA` y `OCTOPUS_PUSH_SUBJECT` en el entorno. En un mismo host, hacé escuchar el proceso en `http://127.0.0.1:5080`; el proxy debe servir todas las rutas en la raíz del dominio. Por ejemplo, con Caddy y DNS apuntando al servidor:

```caddyfile
tablero.ejemplo.com {
    reverse_proxy 127.0.0.1:5080
}
```

La imagen Docker incluida instala el runtime, Azure CLI y la extensión, y ejecuta Octopus con un usuario sin privilegios. Desde **la carpeta publicada**, ejecutá `docker build -t octopus-board .`. Incluye su propio Dockerfile y el script de instalación de Azure CLI. Desde **la raíz del repositorio fuente**, ejecutá `docker build -t octopus-board src/Octopus.Board`. Los ejemplos suponen que definiste las dos variables de arranque en el entorno del shell:

```sh
docker volume create octopus-board-data
docker run -d --name octopus-board --restart unless-stopped -p 127.0.0.1:5080:8080 -v octopus-board-data:/data -e OCTOPUS_ADMIN_LOGIN -e OCTOPUS_ADMIN_PASSWORD -e OCTOPUS_PUSH_SUBJECT -e OCTOPUS_HTTPS=1 octopus-board
```

Conectá el proxy al puerto 5080. Para una prueba exclusivamente en localhost por HTTP, omití `-e OCTOPUS_HTTPS=1`. En Docker la configuración de Azure reside en `/data/azure`. Para credenciales interactivas del contenedor se puede usar `docker exec -it octopus-board az login --use-device-code`. En un servicio de nube configurá una sola réplica, volumen en `/data`, terminación HTTPS, secretos, puerto 8080 y el endpoint `/` para comprobar disponibilidad. El almacenamiento efímero pierde el estado al reemplazar la instancia.

## Resguardo, restauración y recuperación

Detené la instancia antes de copiar. Respaldá **la carpeta completa** de `OCTOPUS_DATA`, incluidos `board.db`, cualquier `board.db-wal` / `board.db-shm`, `keys/` (cookies) y `vapid-p256.json` (Web Push). Protegé y cifrá los respaldos y las credenciales de Azure. Para restaurar, detené el servicio, conservá una copia del directorio actual, instalá el respaldo en la ruta configurada y restablecé dueño/permisos. Reiniciá con la misma configuración y verificá cuenta, equipo y una tarea. Las operaciones de Azure con resultado incierto se comprueban desde su detalle.

Ante una contraseña perdida, un operador con acceso a los datos puede detener el servicio, definir `OCTOPUS_RECOVERY_LOGIN` y `OCTOPUS_RECOVERY_PASSWORD` en el entorno (usá lectura oculta como en el arranque), y ejecutar:

```sh
dotnet artifacts/board/Octopus.Board.dll --reset-password
```

Usá la misma ruta `OCTOPUS_DATA`. La operación invalida las sesiones, dispositivos e invitaciones anteriores de esa cuenta. Quitá ambas variables y reiniciá el servicio normalmente.

## Verificación local

Con .NET 10 y Node.js 24 instalados:

```sh
dotnet publish src/Octopus.Board -c Release -o artifacts/board
node tests/Octopus.Board/smoke.mjs artifacts/board/Octopus.Board.dll
dotnet run --project tests/Octopus.Board/PushChecks
```

Las pruebas HTTP arrancan el servicio real en loopback, usan SQLite temporal y simulan la CLI con un ejecutable que responde comandos y registra llamadas. La prueba de Web Push verifica la firma y los reintentos con transporte en memoria. El flujo `Octopus Board` ejecuta las verificaciones en Windows, macOS y Linux.
