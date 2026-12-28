# Galería y espacios de trabajo

Un clic izquierdo en el icono de ShareX abre la galería junto a la bandeja del monitor actual. Un segundo clic sencillo vuelve a activar la misma ventana. El doble clic, el botón central y el menú contextual conservan su configuración.

## Uso

- **Nuevo espacio** crea una subcarpeta dentro de la carpeta principal de capturas de ShareX y la selecciona. **Vincular carpeta** permite elegir una carpeta existente. Al seleccionar un espacio se guarda su ruta absoluta. El indicador circular y la línea **Guardar en** identifican el destino.
- **Desvincular** quita el espacio seleccionado de la lista y vuelve al destino predeterminado. Conserva la carpeta, los archivos y las entradas que ya existían en el historial.
- **Todas** muestra los archivos de imagen y vídeo que siguen disponibles en el historial, junto con los de las carpetas vinculadas y la carpeta predeterminada actual. Lee solo el primer nivel, sin importar archivos en la base de datos. Incluye los archivos multimedia que ya había en las carpetas. El orden es de modificación más reciente a más antigua.
- **Todas** mantiene el destino activo. **Predeterminado** restaura las reglas normales de ShareX, incluidas las subcarpetas por fecha y las rutas personalizadas por atajo.
- Cada captura, cada disparo automático y cada grabación conserva el espacio que estaba seleccionado al iniciarse. En los espacios personalizados se guarda el archivo directamente. Se desactivan «Guardar como» y «Eliminar archivo» para esa operación. Las demás acciones configuradas, incluidas las de subida, se conservan. Cancelar la captura sigue siendo posible.
- Abre una miniatura para ver la imagen o reproducir el vídeo con la aplicación predeterminada. El sistema genera las miniaturas de vídeo cuando dispone del códec necesario. Usa **F5** para detectar cambios externos y **Esc** para cerrar.
- Para restablecer la acción previa del clic, desmarca **Abrir la galería de espacios de trabajo con un clic** en los ajustes de la aplicación, en la sección de acciones de la bandeja. Si también quieres recuperar las rutas habituales, selecciona **Predeterminado** antes de desmarcarla.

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
