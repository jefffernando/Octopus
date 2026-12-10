# Octopus 1.3 · versión portable

Para traer tus tareas de Azure DevOps, iniciá sesión con `az login`.
En Configuración ingresá organización y proyecto, pulsá **Buscar sprints**, elegí una ruta y guardá.
Pulsá **Importar sprint** en la vista completa o en el menú de la cabecera compacta.
Las tareas nuevas quedan en pausa. Usá ▶ para comenzar a medir una.

## Flujo de Azure DevOps

En **Configuración → Flujos de trabajo**, activá **Ejecutar reglas** para tu organización y proyecto. Pulsá **Aceptar** y después **Guardar**. Cada proyecto tiene su propia definición JSON. Los nombres de estados deben coincidir con el proceso de Boards de ese proyecto.

| Evento del ejemplo | Resultado |
| --- | --- |
| Pulsás Play en una Task importada que está en `New` | Pasa a `Active` y conserva su iteración y su responsable. |
| Se completa un PR vinculado a la Task con destino a `develop` | Si sigue en `Active`, pasa a `Resolved`. El ejemplo comprueba la fecha del último cambio de estado para evitar que un merge anterior vuelva a resolver una tarea que ya tomó QA. |
| QA recibe la nota y abre **Flujos → QA recibió la release note** | QA elige la Task desde el Markdown completo de Rls Notes AZ o ingresa su ID. Con **Buscar sprints** elige la iteración y pulsa **Aplicar en Azure DevOps**. Una sola actualización cambia la iteración y el estado a `Active`. |

Octopus revisa cada tres minutos los PR de las tareas importadas del proyecto mientras está abierto, incluso en la bandeja. Al volver a abrirlo revisa también los merges ocurridos desde que se habilitó el flujo y se importó la tarea. La recepción por QA se registra cuando la persona aplica la acción.

Las reglas habilitadas se evalúan en el orden del arreglo `rules`. Para agregar un paso, elegí un `id` único y uno de los eventos `timer.started`, `timer.paused`, `pr.merged` o `manual`. Podés filtrar con `when.states`, `when.iteration` y, para merges, `when.branch` y `when.stateUnchangedSinceMerge`. `target` admite `task` y `parent`. Las acciones son `setState`, `setIteration` y `addTag`. Si omitís `setIteration`, el ítem conserva su sprint. Podés indicar una iteración fija, `$configuredSprint` o, en acciones manuales, `$selectedSprint`.

## Uso local

Extraé el ZIP completo y abrí Octopus.exe. No requiere instalar .NET.

- Escribí una tarea y presioná Enter para iniciar su reloj.
- Ctrl + Alt + Espacio muestra u oculta la ventana.
- Ctrl + Alt + N permite agregar una tarea desde cualquier aplicación.
- Arrastrá la cabecera para mover Octopus.
- En modo compacto, + abre el campo de captura y ↗ vuelve a la vista completa.
- Clic derecho en la cabecera abre configuración, historial y opciones de ventana.
- Pausá las tareas cuyo tiempo no quieras seguir contando.
- × y Esc ocultan la ventana; para salir, usá el menú del icono de la bandeja.

El umbral inicial de avisos es 20 minutos, configurable. Los avisos requieren
que Octopus esté abierto. Windows puede silenciarlos con No molestar.

Las tareas en marcha cuentan también el tiempo con la aplicación cerrada o
el equipo suspendido. Los tiempos de varias tareas pueden superponerse.

Los datos se guardan en EnCurso-datos junto al ejecutable, o en
%LOCALAPPDATA%\EnCurso si esa carpeta no permite escribir. La ruta efectiva
está en Configuración. Conservá esa carpeta al actualizar o cambiar de PC.

Windows x64. El ejecutable no está firmado digitalmente.
Octopus: licencia MIT (LICENSE). Runtime .NET: avisos en licenses/.
