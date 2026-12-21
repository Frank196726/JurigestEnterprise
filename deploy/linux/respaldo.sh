#!/usr/bin/env bash
# Respaldo diario de la base y los documentos. Se instala como /usr/local/sbin/jurigest-respaldo
# y cron lo ejecuta a las 02:30. Conserva 14 días en este servidor.
#
# Configuración opcional en /etc/jurigest/respaldo.env (permisos 600):
#   DESTINO_EXTERNO="usuario@servidor-respaldos:/ruta/jurigest"   # copia fuera del servidor (rsync sobre SSH)
#   ALERTA_URL="https://..."                                      # webhook que recibe un POST si el respaldo falla
#   ALERTA_CORREO="admin@dominio"                                 # alternativa: correo vía "mail" si está instalado
set -euo pipefail
umask 077

DIAS=14
FECHA="$(date +%Y%m%d-%H%M%S)"
DIR=/var/backups/jurigest
ARCHIVO_SQL="$DIR/sql/JurigestEnterprise_$FECHA.bak"

DESTINO_EXTERNO=""
ALERTA_URL=""
ALERTA_CORREO=""
# shellcheck disable=SC1091
[ -f /etc/jurigest/respaldo.env ] && . /etc/jurigest/respaldo.env

alertar() {
    local mensaje="Jurigest: el respaldo falló en $(hostname) el $(date '+%F %T') (paso: ${PASO:-desconocido})."
    echo "$(date '+%F %T') ERROR $mensaje" >&2
    if [ -n "$ALERTA_URL" ]; then
        curl -fsS -m 20 -X POST -H 'Content-Type: application/json' \
            -d "{\"text\":\"$mensaje\"}" "$ALERTA_URL" >/dev/null 2>&1 || true
    fi
    if [ -n "$ALERTA_CORREO" ] && command -v mail >/dev/null 2>&1; then
        echo "$mensaje" | mail -s "Jurigest: respaldo fallido" "$ALERTA_CORREO" || true
    fi
}
trap alertar ERR

SQLCMD=(/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b)

PASO="respaldo de la base de datos"
SQLCMDPASSWORD="$(cat /root/.jurigest-sa)" "${SQLCMD[@]}" -Q \
    "BACKUP DATABASE [JurigestEnterprise] TO DISK = N'$ARCHIVO_SQL' WITH CHECKSUM, INIT;"

# Comprueba que el .bak sea legible y su checksum válido antes de comprimirlo.
# No sustituye una restauración de prueba (ver más abajo).
PASO="verificación del respaldo (RESTORE VERIFYONLY)"
SQLCMDPASSWORD="$(cat /root/.jurigest-sa)" "${SQLCMD[@]}" -Q \
    "RESTORE VERIFYONLY FROM DISK = N'$ARCHIVO_SQL' WITH CHECKSUM;"

PASO="compresión del respaldo de la base"
gzip "$ARCHIVO_SQL"

PASO="respaldo de documentos"
tar -czf "$DIR/documentos/documentos_$FECHA.tar.gz" -C /var/lib/jurigest documentos

if [ -n "$DESTINO_EXTERNO" ]; then
    PASO="copia al destino externo"
    rsync -a -e "ssh -o BatchMode=yes" \
        "$DIR/sql/JurigestEnterprise_$FECHA.bak.gz" \
        "$DIR/documentos/documentos_$FECHA.tar.gz" \
        "$DESTINO_EXTERNO/"
else
    echo "$(date '+%F %T') AVISO: DESTINO_EXTERNO no está configurado; las copias solo existen en este servidor." >&2
fi

PASO="limpieza de respaldos antiguos"
find "$DIR/sql" -name '*.bak.gz' -mtime +$DIAS -delete
find "$DIR/documentos" -name '*.tar.gz' -mtime +$DIAS -delete

echo "$(date '+%F %T') respaldo correcto: $FECHA"
