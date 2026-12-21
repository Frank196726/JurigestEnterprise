# Operación en producción

## Arquitectura recomendada

Publique `Jurigest.Web` y `Jurigest.API` como procesos separados detrás de IIS, Nginx o un balanceador que termine TLS. SQL Server debe aceptar conexiones cifradas y no debe exponerse a Internet.

Para un servidor virtual Ubuntu 24.04 hay una instalación automatizada con Nginx, SQL Server Express, HTTPS y respaldos: vea [DESPLIEGUE_VPS.md](DESPLIEGUE_VPS.md).

## Secretos y configuración

Use variables de entorno o el almacén de secretos de la plataforma. Tome `deploy/production.env.example` únicamente como catálogo de claves. No copie claves JWT, contraseñas SMTP ni cadenas de conexión al repositorio.

Antes de iniciar, reemplace `AllowedHosts` y `ReverseProxy:KnownProxy` por el dominio y la dirección interna reales. La clave JWT debe tener al menos 64 caracteres aleatorios. La URL pública y la comunicación Web→API deben usar HTTPS.

## Publicación

```powershell
dotnet publish src/Jurigest.API/Jurigest.API.csproj -c Release -o build/api
dotnet publish src/Jurigest.Web/Jurigest.Web.csproj -c Release -o build/web
dotnet ef database update --project src/Jurigest.Persistence --startup-project src/Jurigest.API --configuration Release --connection "<cadena de conexión de producción>"
```

En el VPS, el activador proporciona `JURIGEST_MIGRATION_CONNECTION` únicamente al proceso de migración con la cuenta `jurigest_migrator`. No configure esa variable en la API ni en la Web. Para el comando manual anterior sin esa variable, `--connection` es obligatorio: sin él, `dotnet ef` usa la cadena fija de `JurigestDbContextFactory` (`localhost\SQLEXPRESS`) y migra la base local en vez de la de producción.

Ejecute las migraciones una sola vez antes de habilitar la nueva versión. Use una identidad de servicio sin permisos administrativos del sistema operativo.

## Verificación

- `GET /health/live`: confirma que el proceso API responde.
- `GET /health/ready`: confirma conectividad con SQL Server.
- Inicie sesión y revise `/sistema`.
- Verifique creación de una causa, diligencia y descarga de la exportación judicial.

Los logs se emiten como JSON a la salida estándar. La plataforma debe recolectarlos, conservarlos y generar alertas por respuestas 500, indisponibilidad y fallos reiterados de autenticación.

## Respaldo y recuperación

La descarga de `/sistema` es una exportación parcial de datos judiciales para inspección (queda auditada); no reemplaza un respaldo. Configure respaldos nativos cifrados de SQL Server y del directorio de documentos. Pruebe la recuperación en un ambiente aislado al menos trimestralmente.

Procedimiento de recuperación:

1. Deshabilitar temporalmente el acceso de usuarios.
2. Conservar una copia del estado actual.
3. Restaurar SQL Server y el directorio documental con marcas de tiempo compatibles.
4. Ejecutar las migraciones pendientes.
5. Validar `/health/ready`, conteos y archivos.
6. Habilitar el acceso y documentar el incidente.

Nunca restaure directamente sobre producción sin validar antes el respaldo en un entorno aislado.
