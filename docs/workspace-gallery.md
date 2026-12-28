# Galería y espacios de trabajo

Un clic o doble clic izquierdo en el icono de ShareX abre la galería junto a la bandeja del monitor actual. Si ya está abierta, se vuelve a activar la misma galería. Al abrir el ejecutable normalmente o elegir **Mostrar ShareX** también aparece la galería. El inicio silencioso sigue funcionando. Para abrir la ventana grande, elige **Ajustes → Ventana principal de ShareX**.

## Uso

- Selecciona una captura y pulsa **Editar** en la barra inferior, **Ctrl+E** o **Editar** en el menú contextual. Puedes recortar, dibujar, añadir texto y copiar el resultado. **Guardar** reemplaza la imagen y **Guardar como** permite crear otra copia. Para vídeos y GIF el botón abre el recortador correspondiente. Al cerrar el editor se recupera la galería y se actualizan las miniaturas. Abrir el editor no inicia tareas de captura ni de subida.
- **Ctrl+F** lleva al buscador. En **Ajustes** puedes ordenar por fecha o nombre, ajustar el tamaño de las miniaturas y activar **Siempre visible** (**F8**). Para cambiar el tamaño usa **Ctrl** y la rueda del ratón, **Ctrl +** o **Ctrl −**. **Ctrl+0** restaura el tamaño original. Estas preferencias se conservan al reiniciar.
- **Ajustes**, arriba a la derecha, abre la configuración de la aplicación, los atajos de teclado, las tareas y los destinos de subida disponibles. **Captura de pantalla**, **Grabación de pantalla** y **Nombres de archivo** llevan a sus secciones de los ajustes predeterminados. Estos ajustes son comunes a los espacios. Para acceder a las demás herramientas, elige **Ventana principal de ShareX**.
- **Nuevo espacio** crea una subcarpeta dentro de la carpeta principal de capturas de ShareX y la selecciona. **Vincular carpeta** permite elegir una carpeta existente. Al seleccionar un espacio se guarda su ruta absoluta. El indicador circular y la línea **Guardar en** identifican el destino.
- **Desvincular** quita el espacio seleccionado de la lista y vuelve al destino predeterminado. Conserva la carpeta, los archivos y las entradas que ya existían en el historial.
- **Todas** muestra los archivos de imagen y vídeo que siguen disponibles en el historial, junto con los de las carpetas vinculadas y la carpeta predeterminada actual. Lee solo el primer nivel, sin importar archivos en la base de datos. Incluye los archivos multimedia que ya había en las carpetas. El orden es de modificación más reciente a más antigua.
- **Todas** mantiene el destino activo. **Predeterminado** restaura las reglas normales de ShareX, incluidas las subcarpetas por fecha y las rutas personalizadas por atajo.
- Arrastra una o varias imágenes o vídeos desde el Explorador a la galería para copiarlos en la carpeta indicada en **Guardar en**, incluso en **Todas**. También puedes soltarlos sobre el nombre de otro espacio sin cambiar el destino de las próximas capturas. La vista previa muestra la carpeta de destino. Se conservan los originales, se omiten los archivos que ya están en esa carpeta y los nombres repetidos reciben un sufijo como ` (2)`. Esta acción no sube archivos ni ejecuta tareas de captura.
- Cada captura, cada disparo automático y cada grabación conserva el espacio que estaba seleccionado al iniciarse. En los espacios personalizados se guarda el archivo directamente. Se desactivan «Guardar como» y «Eliminar archivo» para esa operación. Las demás acciones configuradas, incluidas las de subida, se conservan. Cancelar la captura sigue siendo posible.
- Haz clic en una miniatura para seleccionarla. **Copiar archivo** o **Ctrl+C** copia el PNG, el MP4 u otro archivo seleccionado para pegarlo con **Ctrl+V**. El menú del botón derecho también permite **Copiar imagen** para pegar la captura directamente en un documento. Haz doble clic o pulsa **Intro** para abrir el archivo.
- Con **Ctrl + clic** añades o quitas archivos de la selección. **Mayús + clic** selecciona un intervalo, incluso entre filas. **Ctrl + Mayús + clic** añade un intervalo y **Ctrl+A** selecciona todos los archivos visibles. **Ctrl+C** copia la selección completa.
- Arrastra desde un hueco entre las miniaturas para seleccionar con un rectángulo. Mantén **Mayús** para añadir a la selección o **Ctrl** para invertir la selección dentro del rectángulo. Acerca el puntero al borde superior o inferior para desplazarte. **Esc** recupera la selección anterior y hacer clic en un hueco la borra.
- Al arrastrar desde una miniatura aparece una vista previa pequeña junto al puntero. Si arrastras varios archivos, un contador indica cuántos llevas. El espacio de destino se resalta y la vista previa indica **Mover** o **Copiar**. Para consultar la ruta completa, deja el puntero quieto sobre la miniatura sin arrastrarla.
- Para adjuntar archivos a otra aplicación, arrastra desde una miniatura y cruza el borde de la ventana. El destino debe aceptar archivos. Se ofrecen como copia y se conservan los originales. **Ctrl+Mayús+C** copia las rutas como texto, una por línea.
- Para **mover** la selección, arrastra una de sus miniaturas al nombre de otro espacio de la barra lateral. Para **copiar**, mantén **Ctrl** al soltar. Acerca el puntero al borde superior o inferior de la lista para desplazarla. **Esc** cancela el arrastre. También puedes usar **Mover a** o **Copiar a** con el botón derecho. **Todas** no es una carpeta de destino. El espacio activo no cambia y los archivos existentes se conservan.
- Para enviar uno o varios archivos a la Papelera, pulsa **Supr**, haz clic en el icono de papelera junto a **Copiar** o abre el menú de una miniatura seleccionada y elige **Eliminar**. Revisa los nombres y las carpetas en la confirmación del grupo. **Esc** cancela y conserva la selección. Si falla algún archivo, la galería indica cuántos se enviaron y mantiene seleccionados los que sigan disponibles. Se conserva el historial y cualquier copia que hayas subido. La opción se desactiva en sistemas sin soporte de Papelera.
- Con un solo archivo seleccionado, el menú del botón derecho también permite **Mostrar en carpeta** y **Cambiar nombre** (**F2**). Al cambiar el nombre se conserva la extensión y se actualiza la ruta en el historial. No se sobrescriben archivos.
- El sistema genera las miniaturas de vídeo cuando dispone del códec necesario. Usa **F5** para detectar cambios externos y **Esc** para cerrar.
- Para restablecer las acciones anteriores de clic y doble clic, desmarca **Usar la galería al abrir ShareX y al hacer clic o doble clic en el icono** en los ajustes de la aplicación, en la sección de acciones de la bandeja. Si también quieres recuperar las rutas habituales, selecciona **Predeterminado** antes de desmarcarla.

## Compilación local en Windows x64

Se necesita PowerShell 7, el [SDK de .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0) y GitHub CLI con sesión iniciada para descargar los paquetes si no están instalados. Ejecuta desde la raíz de la rama `feature/workspace-gallery`.

```powershell
pwsh -File .\Scripts\BuildWorkspaceGallery.ps1
```

Si usas un SDK local, añade `-DotNetPath 'C:\ruta\al\sdk\dotnet.exe'` al comando de PowerShell.

El script usa el [paquete avalonia-nuget del build original](https://github.com/ShareX/ShareX/actions/runs/52207824980/artifacts/18015421129) para `f37106a` en la carpeta hermana indicada por `NuGet.config`. Si caduca el artefacto, prepara los paquetes siguiendo [Building](cross-platform.md#building) y vuelve a ejecutar el script. Se ejecutan las pruebas de espacios y se genera una versión autónoma sin instalarla. El script copia el FFmpeg de la instalación habitual de ShareX si existe y la versión de prueba aún no tiene uno. Para la grabación nativa de Windows no hace falta FFmpeg.

Cierra las otras instancias de ShareX y abre el ejecutable con doble clic. El archivo vacío `Portable` que hay a su lado activa el perfil independiente de la subcarpeta `ShareX`. Mantén todos los archivos juntos en una carpeta con permisos de escritura. El perfil inicial está en español y tiene desactivada la búsqueda de actualizaciones. Si quieres ver capturas anteriores, vincula su carpeta.

```powershell
& .\ShareX\bin\Gallery\win-x64\ShareX.exe
```

## Verificación manual

1. Crea dos espacios, A y B. Activa A y realiza una captura por atajo y otra desde la galería. Comprueba en el explorador que ambas están en A.
2. Inicia una grabación en A. Elige B antes de terminar. El vídeo debe quedar en A y la captura siguiente en B. Repite con GIF.
3. En **Todas**, comprueba que las imágenes y los vídeos aparecen una sola vez. Filtra por tipo y nombre y vuelve a capturar. El destino debe seguir siendo B.
4. Reinicia con el mismo perfil y comprueba la marca en B. Restablece **Predeterminado** y verifica que vuelve a aplicarse el patrón anterior de ShareX.
5. En **Ajustes**, abre **Captura de pantalla**. Sin cerrar esa ventana, vuelve a la galería y elige **Grabación de pantalla**. Comprueba que la misma ventana muestra la sección de grabación. Prueba **Nombres de archivo** con una búsqueda previa en los ajustes. Comprueba que la galería conserva el espacio activo y los filtros.
6. Selecciona una captura y copia el archivo con **Ctrl+C**. Pégalo en una carpeta vacía. Repite con un vídeo desde el menú contextual. Comprueba que solo el doble clic o **Intro** abre el archivo y que al cambiar de espacio se limpia la selección.
7. Usa copias de prueba para cambiar el nombre de una foto y de un vídeo. Prueba un nombre ya usado, cancela una eliminación y confirma otra. Comprueba la carpeta, la galería y la Papelera de Windows.
8. Arrastra una foto y un vídeo sobre las miniaturas y comprueba que los originales siguen en su sitio. Repite sobre el nombre de otro espacio, comprueba los nombres en ambas carpetas y verifica que el indicador de destino no ha cambiado.
9. Con la galería activada y la acción clásica de doble clic configurada como abrir la ventana principal, prueba un clic, dos clics rápidos y varios dobles clics en la bandeja. Abre de nuevo el ejecutable. Solo debe haber una galería. Comprueba que **Ajustes → Ventana principal de ShareX** sigue abriendo la interfaz completa.
10. En A, selecciona una imagen y un vídeo con **Ctrl** y arrástralos a B. Comprueba que A sigue activo y que el historial apunta a las rutas de B. Prueba **Mayús** entre filas y vuelve a arrastrar manteniendo **Ctrl** para conservar los originales. Cancela otro arrastre con **Esc**.
11. Selecciona dos archivos de prueba, deja un tercero sin marcar y pulsa **Supr**. Comprueba las dos rutas y cancela con **Esc**. La selección debe seguir intacta. Repite desde **Eliminar (2)** y confirma. Comprueba que solo los dos archivos seleccionados aparecen en la Papelera y que el tercero sigue en la galería.
12. Con varias filas de archivos de prueba, arrastra desde el espacio entre dos miniaturas. Cambia la dirección, reduce el rectángulo y desplázate hasta el final. Comprueba que las filas que ya no están en pantalla siguen la selección. Repite con **Ctrl**, **Mayús** y **Esc**. Arrastra la selección al Explorador y comprueba que los originales se conservan.
13. Abre una imagen de prueba con **Ctrl+E**. Cierra sin guardar, comprueba el original y repite desde **Editar**. Recorta y guarda. Verifica la miniatura, el archivo y la selección al volver. Elige un vídeo y comprueba que **Recortar vídeo** abre el archivo correcto. Prueba los cambios de orden y tamaño con la selección activa.
14. Espera a que aparezca la ruta de un vídeo al pasar el ratón. Arrástralo lentamente y comprueba que la ruta desaparece, la galería permanece visible y la miniatura sigue al puntero. Mantén el puntero sobre otro espacio, pulsa **Ctrl** y cancela con **Esc**. La ayuda con la ruta debe volver a funcionar.
