# Octopus 1.2.0 · prueba local

Para traer tus tareas de Azure DevOps, iniciá sesión con `az login`.
En Configuración ingresá organización y proyecto, pulsá **Buscar sprints**, elegí una ruta y guardá.
Pulsá **Importar sprint** en la vista completa o en el menú de la cabecera compacta.
Las tareas nuevas quedan en pausa. Usá ▶ para comenzar a medir una.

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
