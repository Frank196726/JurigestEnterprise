"""Carga de gestiones en un registro histórico de preparación, sin tocar las tablas EF.

Python 3.10+ en Windows: py -m pip install openpyxl pyodbc
Requiere Microsoft ODBC Driver 18 para SQL Server y autenticación integrada.
Vista previa local (sin conexión):
  py importar_gestiones.py listado.xlsx --receptor "Nombre completo"
Comparar con SQL sin guardar:
  py importar_gestiones.py listado.xlsx --receptor "Nombre completo" --comparar
Guardar solo en preparación:
  py importar_gestiones.py listado.xlsx --receptor "Nombre completo" --guardar
Pruebas sin SQL: py importar_gestiones.py --pruebas

Conservar la columna O en futuras exportaciones. Si falta un ID, la fila
queda pendiente salvo que se confirme como nueva con --nueva-fila NUMERO.
Recuperar el ID generado del informe antes de actualizarla. Los conflictos
requieren revisión. No se infieren pagos, no se borran filas ni se cambian
causas, diligencias o recibos de producción.
"""
import argparse
from collections import Counter, defaultdict
from datetime import date, datetime
import json
import re
from uuid import uuid4

HEAD = ("RECEPTOR ASIGNADO|NOMBRE NOTIFICADO|RUT NOTIFICADO|DIRECCION NOTIFICADO|"
        "COMUNA NOTIFICADO|ROL|TRIBUNAL|CARATULADO|ABOGADO|FECHA ENCARGO|"
        "FECHA EJECUCION|DILIGENCIA|RESULTADO|N° RECIBO|ID GESTIÓN").split("|")


def value(x):
    if isinstance(x, date):
        return x.strftime("%d-%m-%Y")
    return "" if x is None else str(x).strip()


def read(path):
    from openpyxl import load_workbook
    book = load_workbook(path, read_only=True, data_only=False, keep_links=False)
    try:
        rows = book["Listado Gestiones"].iter_rows(max_col=15, values_only=True)
        header = [value(x).upper() for x in next(rows)]
        if header[:14] != HEAD[:14] or header[14] not in ("", HEAD[14]):
            raise ValueError("Revisar encabezados A:O de Listado Gestiones")
        result = []
        for i, row in enumerate(rows, 2):
            fields = [value(x) for x in row]
            if any(fields):
                if any(x.startswith("=") for x in fields):
                    raise ValueError(f"Se requieren valores fijos en la fila {i}")
                result.append((i, fields))
        return result
    finally:
        book.close()


def key(r):
    # La coincidencia sirve para detener altas dudosas, nunca para fusionar.
    return tuple(r[i].upper() for i in (0, 2, 5, 6, 9, 11))


def normalized(row):
    fields = row.copy()
    if re.match(r"[0-9]", fields[5]):
        fields[5] = "C-" + fields[5]
    return fields


def plan(rows, receptor, history, confirmed):
    # Comparar con el rol normalizado y almacenar siempre el dato de origen.
    originals = dict(rows)
    current = [(i, normalized(r)) for i, r in rows]
    previous = {uid: [normalized(r) for r in versions] for uid, versions in history.items()}
    for i, uid, action, _ in compare_rows(current, receptor, previous, confirmed):
        yield i, uid, action, originals[i][:14] + [uid]


def compare_rows(rows, receptor, history, confirmed):
    receptor = receptor.strip().upper()
    if not receptor or receptor == "SIN RECEPTOR ASIGNADO":
        raise ValueError("Seleccione un receptor identificado")
    selected = [(i, r) for i, r in rows if r[0].upper() == receptor]
    if not selected or confirmed - {i for i, r in selected if not r[14]}:
        raise ValueError("Compruebe receptor y filas nuevas sin ID")
    ids = Counter(r[14].upper() for _, r in rows if r[14])
    counts = Counter(tuple(r[:14]) for _, r in selected)
    keys = Counter(key(r) for _, r in selected)
    known = defaultdict(set)
    bodies = defaultdict(set)
    for uid, versions in history.items():
        for r in versions:
            known[key(r)].add(uid)
            bodies[tuple(r[:14])].add(uid)
    for i, r in selected:
        uid = r[14].upper()
        old = history.get(uid, [])
        body = tuple(r[:14])
        action = "Alta"
        if not all(r[k] for k in (5, 6, 9, 11)):
            action = "Revisar campos"
        elif uid and (ids[uid] > 1 or not re.fullmatch("[A-Z0-9_-]{1,80}", uid)):
            action = "Revisar ID"
        elif counts[body] > 1 or bodies[body] - {uid}:
            action = "Revisar duplicado"
        elif old:
            if key(old[-1]) != key(r) or old[-1][:10] != r[:10]:
                action = "Revisar identidad"
            elif old[-1][:14] == r[:14]:
                action = "Sin cambios"
            elif any(v[:14] == r[:14] for v in old):
                action = "Revisar versión anterior"
            elif any(old[-1][j] and old[-1][j] != r[j] and
                     not (j == 10 and old[-1][j].lower().startswith("sin fecha"))
                     for j in (10, 12, 13)):
                action = "Revisar reemplazo"
            else:
                action = "Actualizar"
        elif known[key(r)] or (not uid and keys[key(r)] > 1):
            action = "Revisar coincidencia"
        elif not uid:
            if i in confirmed:
                uid = "G-" + uuid4().hex.upper()
            else:
                action = "Revisar sin ID"
        yield i, uid, action, r[:14] + [uid]


DDL = """
IF OBJECT_ID(N'dbo.JurigestCargaHistorial',N'U') IS NULL
CREATE TABLE dbo.JurigestCargaHistorial(
    VersionId bigint IDENTITY PRIMARY KEY,
    IdGestion varchar(80) NOT NULL,
    Receptor nvarchar(300) NOT NULL,
    Lote uniqueidentifier NOT NULL,
    Fila int NOT NULL,
    Datos nvarchar(max) NOT NULL,
    FechaUTC datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    Usuario sysname NOT NULL DEFAULT ORIGINAL_LOGIN(),
    UNIQUE(Lote,IdGestion)
)
"""


def stage(db, rows, args):
    history = defaultdict(list)
    if db is not None:
        cur = db.cursor()
        cur.execute("SET XACT_ABORT ON; SET TRANSACTION ISOLATION LEVEL SERIALIZABLE")
        if args.guardar:
            cur.execute(DDL)
            cur.execute("""IF COL_LENGTH('dbo.JurigestCargaHistorial','RolNormalizado') IS NULL
ALTER TABLE dbo.JurigestCargaHistorial ADD RolNormalizado AS
(CASE WHEN LEFT(LTRIM(JSON_VALUE(Datos,'$[5]')),1) COLLATE Latin1_General_100_BIN2 LIKE '[0-9]'
 THEN N'C-'+LTRIM(RTRIM(JSON_VALUE(Datos,'$[5]'))) ELSE JSON_VALUE(Datos,'$[5]') END);""")
        if cur.execute("SELECT OBJECT_ID(N'dbo.JurigestCargaHistorial',N'U')").fetchone()[0]:
            for uid, data in cur.execute(
                "SELECT IdGestion, Datos FROM dbo.JurigestCargaHistorial ORDER BY VersionId"
            ):
                history[uid].append(json.loads(data))
    actions = list(plan(rows, args.receptor, history, set(args.nueva_fila)))
    lot = str(uuid4())
    if args.guardar:
        for i, uid, op, r in actions:
            if op in ("Alta", "Actualizar"):
                cur.execute("INSERT dbo.JurigestCargaHistorial "
                            "(IdGestion,Receptor,Lote,Fila,Datos) VALUES (?,?,?,?,?)",
                            uid, r[0], lot, i, json.dumps(r, ensure_ascii=False))
        db.commit()
        print("Lote de preparación:", lot)
    else:
        print("Simulación sin escritura", "(solo archivo)" if db is None else "(con SQL)")
    print("Seleccionadas:", len(actions), "Excluidas:", len(rows)-len(actions))
    print(dict(Counter(a[2] for a in actions)))
    for i, uid, op, _ in actions:
        if op.startswith("Revisar") or (args.guardar and i in args.nueva_fila):
            print(i, op, uid)


def tests():
    a = ["R", "Persona", "1", "Casa", "Comuna", "1-26", "T", "C", "A",
         "01-01-2026", "Sin fecha ejecución", "D", "", "", "G-1"]
    b = a.copy()
    b[10], b[12], b[13] = "02-01-2026", "Resultado", "R1"
    def check(records, hist=None, new=()):
        return [x[2] for x in plan(list(enumerate(records, 2)), "R", hist or {}, set(new))]
    assert check([a, ["S"] + a[1:14] + ["G-2"]]) == ["Alta"]
    assert check([a, b]) == ["Revisar ID"] * 2
    assert check([a, a[:14]+["G-2"]]) == ["Revisar duplicado"] * 2
    assert check([a], {"G-1":[a]}) == ["Sin cambios"]
    assert check([b], {"G-1":[a]}) == ["Actualizar"]
    assert check([a], {"G-1":[a,b]}) == ["Revisar versión anterior"]
    assert check([b[:14]+["G-2"]], {"G-1":[a]}) == ["Revisar coincidencia"]
    assert check([a[:14]+[""]]) == ["Revisar sin ID"]
    assert check([a[:14]+[""]], new=[2]) == ["Alta"]
    assert check([a], {"G-1":[["S"] + a[1:]]}) == ["Revisar identidad"]
    assert normalized(a)[5] == "C-1-26" and a[5] == "1-26"
    assert check([normalized(a)], {"G-1":[a]}) == ["Sin cambios"]
    assert normalized(a[:5]+["E-1-26"]+a[6:])[5] == "E-1-26"
    print("13 pruebas correctas")


def restore_original(rows):
    # Solo la exportación inicial sin columna O, cotejada con el Excel conectado.
    expected = [[859278087,200762265],[910611527,55257637],[222638610,411352381],[847545329,767857888],[175495726,697001466],[868483538,565838895]]
    if len(rows) != 2191 or any(i != n or r[14] for n,(i,r) in enumerate(rows,2)):
        raise ValueError("Se esperaba el lote inicial sin ID")
    checks = []
    for pos in range(0,len(rows),400):
        a = b = 0
        for _,r in rows[pos:pos+400]:
            for c in json.dumps(r[:14],ensure_ascii=False,separators=(',',':')):
                a = (a*131 + ord(c)) % 1000000007
                b = (b*257 + ord(c)) % 1000000009
        checks.append([a,b])
    if checks != expected:
        raise ValueError(f"Contenido u orden diferente: {checks}")
    for i,r in rows:
        r[14] = f"G-20261220-071201-{i-1:04d}"
    print("Lote original verificado en seis bloques")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("archivo", nargs="?")
    p.add_argument("--receptor")
    p.add_argument("--nueva-fila", type=int, action="append", default=[])
    p.add_argument("--pruebas", action="store_true")
    mode = p.add_mutually_exclusive_group()
    mode.add_argument("--comparar", action="store_true")
    mode.add_argument("--guardar", action="store_true")
    p.add_argument("--lote-original", action="store_true", help="Solo exportación inicial 20122026_071201 sin ID")
    args = p.parse_args()
    if args.pruebas:
        return tests()
    if not args.archivo or not args.receptor:
        p.error("Indique archivo y --receptor")
    rows = read(args.archivo)
    if args.lote_original:
        restore_original(rows)
    if not (args.comparar or args.guardar):
        return stage(None, rows, args)
    import pyodbc
    db = pyodbc.connect("DRIVER={ODBC Driver 18 for SQL Server};SERVER=lpc:.\\SQLEXPRESS;"
                        "DATABASE=JurigestEnterprise;Trusted_Connection=yes;Encrypt=yes;TrustServerCertificate=yes;",
                        autocommit=False, timeout=15)
    try:
        stage(db, rows, args)
    finally:
        db.close()


if __name__ == "__main__":
    main()
