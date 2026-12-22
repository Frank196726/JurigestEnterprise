-- Preparación local. Ejecutar con sqlcmd -b -f 65001. Sin cambios en tablas operativas.
SET XACT_ABORT ON;
IF DB_NAME() <> 'JurigestEnterprise' THROW 51000,'Base inesperada',1;
BEGIN TRANSACTION;
GO
CREATE OR ALTER VIEW dbo.CargaPatricioGestiones AS
WITH versiones AS (
 SELECT *, ROW_NUMBER() OVER(PARTITION BY IdGestion ORDER BY VersionId DESC) rn
 FROM dbo.JurigestCargaHistorial
), datos AS (
 SELECT IdGestion, VersionId,Lote,Fila,Receptor,RolNormalizado,
 JSON_VALUE(Datos,'$[5]') RolOriginal,
 JSON_VALUE(Datos,'$[6]') TribunalOriginal,
 JSON_VALUE(Datos,'$[7]') CaratulaOriginal,
 JSON_VALUE(Datos,'$[1]') NombreNotificado,
 JSON_VALUE(Datos,'$[2]') RutOriginal,
 JSON_VALUE(Datos,'$[3]') Direccion,
 JSON_VALUE(Datos,'$[4]') Comuna,
 JSON_VALUE(Datos,'$[8]') AbogadoOriginal,
 TRY_CONVERT(date,JSON_VALUE(Datos,'$[9]'),105) FechaEncargo,
 TRY_CONVERT(date,JSON_VALUE(Datos,'$[10]'),105) FechaEjecucion,
 JSON_VALUE(Datos,'$[11]') Diligencia,JSON_VALUE(Datos,'$[12]') Resultado,
 NULLIF(JSON_VALUE(Datos,'$[13]'),'') NumeroRecibo
 FROM versiones WHERE rn=1 AND Receptor=N'Patricio E Bobadilla Cornejo'
), normal AS (
 SELECT *, UPPER(REPLACE(REPLACE(REPLACE(RutOriginal,'.',''),'-',''),' ','')) Rut,
 REPLACE(REPLACE(REPLACE(TRIM(CaratulaOriginal),'  ',' '),'  ',' '),'  ',' ') Caratula,
 REPLACE(REPLACE(REPLACE(TribunalOriginal,N'°',''),N'º',''),' ','') ClaveTribunal,
 CASE WHEN RolNormalizado LIKE '[CE]-[0-9]%-20[0-9][0-9]' THEN LEFT(RolNormalizado,LEN(RolNormalizado)-4)+RIGHT(RolNormalizado,2)
 WHEN RolNormalizado LIKE '[CE]-[0-9]%-[0-9][0-9]' THEN RolNormalizado END Rit
 FROM datos
), catalogo AS (
 SELECT Nombre,Id,REPLACE(REPLACE(REPLACE(Nombre,N'°',''),N'º',''),' ','') clave
 FROM dbo.Tribunales WHERE Activo=1
)
SELECT n.*, t.Id TribunalId,t.Nombre Tribunal,tc.Id TipoCausaId,
 CASE WHEN n.Rit IS NOT NULL AND t.Id IS NOT NULL THEN CONCAT(n.Rit,'|',CONVERT(varchar(36),t.Id)) END ClaveCausa,
 CASE WHEN LEN(n.Rut) BETWEEN 2 AND 9 AND TRY_CONVERT(int,LEFT(n.Rut,CASE WHEN LEN(n.Rut)>1 THEN LEN(n.Rut)-1 ELSE 0 END))>0
 AND RIGHT(n.Rut,1)=SUBSTRING('0K987654321',1+v.suma%11,1) THEN 1 ELSE 0 END RutValido
FROM normal n
OUTER APPLY (SELECT TOP 1 Id,Nombre FROM catalogo WHERE clave=n.ClaveTribunal AND (SELECT COUNT(*) FROM catalogo WHERE clave=n.ClaveTribunal)=1) t
LEFT JOIN dbo.TiposCausa tc ON tc.Codigo=LEFT(n.RolNormalizado,1) AND tc.Activo=1
CROSS APPLY (SELECT TRY_CONVERT(int,SUBSTRING(REVERSE(n.Rut)+N'00000000',2,1))*2+
 TRY_CONVERT(int,SUBSTRING(REVERSE(n.Rut)+N'00000000',3,1))*3+
 TRY_CONVERT(int,SUBSTRING(REVERSE(n.Rut)+N'00000000',4,1))*4+
 TRY_CONVERT(int,SUBSTRING(REVERSE(n.Rut)+N'00000000',5,1))*5+
 TRY_CONVERT(int,SUBSTRING(REVERSE(n.Rut)+N'00000000',6,1))*6+
 TRY_CONVERT(int,SUBSTRING(REVERSE(n.Rut)+N'00000000',7,1))*7+
 TRY_CONVERT(int,SUBSTRING(REVERSE(n.Rut)+N'00000000',8,1))*2+
 TRY_CONVERT(int,SUBSTRING(REVERSE(n.Rut)+N'00000000',9,1))*3 AS suma) v;
GO
CREATE OR ALTER VIEW dbo.CargaPatricioCausas AS
WITH grupos AS (
 SELECT ClaveCausa,Rit,Tribunal,TribunalId,TipoCausaId,COUNT(*) Gestiones,
 COUNT(DISTINCT Caratula) Variantes,CASE WHEN COUNT(DISTINCT Caratula)=1 THEN MIN(Caratula) END Caratula,
 MIN(FechaEncargo) PrimerEncargo,MAX(FechaEjecucion) UltimaEjecucion,
 COUNT(DISTINCT CASE WHEN RutValido=1 THEN Rut END) RutDistintos,
 SUM(1-RutValido) FilasRutInvalido
 FROM dbo.CargaPatricioGestiones WHERE ClaveCausa IS NOT NULL
 GROUP BY ClaveCausa,Rit,Tribunal,TribunalId,TipoCausaId
)
SELECT g.*,c.Id CausaExistenteId,
 CASE WHEN Variantes<>1 OR NULLIF(Caratula,'') IS NULL THEN 'Revisar caratula'
 WHEN g.TipoCausaId IS NULL THEN 'Revisar tipo'
 WHEN c.Id IS NOT NULL THEN 'Contrastar existente'
 ELSE 'Consolidada' END EstadoCarga
FROM grupos g LEFT JOIN dbo.Causas c ON c.Rit=g.Rit AND c.Tribunal=g.Tribunal;
GO
CREATE OR ALTER VIEW dbo.CargaPatricioNotificados AS
SELECT ClaveCausa,Rit,Tribunal,Rut,COUNT(*) Gestiones,
 COUNT(DISTINCT NombreNotificado) VariantesNombre,
 CASE WHEN COUNT(DISTINCT NombreNotificado)=1 THEN MIN(NombreNotificado) END Nombre,
 MIN(FechaEncargo) PrimerEncargo,MAX(FechaEjecucion) UltimaEjecucion
FROM dbo.CargaPatricioGestiones
WHERE ClaveCausa IS NOT NULL AND RutValido=1
GROUP BY ClaveCausa,Rit,Tribunal,Rut;
GO
-- Un registro por gestión con las excepciones visibles y referencia a la fila de origen.
CREATE OR ALTER VIEW dbo.CargaPatricioRevision AS
SELECT g.IdGestion,g.Fila,g.RolOriginal,g.Rit,g.Tribunal,g.CaratulaOriginal,
 g.NombreNotificado,g.RutOriginal,g.FechaEncargo,g.FechaEjecucion,g.Diligencia,g.Resultado,g.NumeroRecibo,
 c.CausaExistenteId,c.EstadoCarga,n.VariantesNombre,
 CASE WHEN g.Rit IS NULL THEN 1 ELSE 0 END RevisarRol,
 CASE WHEN g.TribunalId IS NULL THEN 1 ELSE 0 END RevisarTribunal,
 CASE WHEN g.RutValido=0 OR ISNULL(n.VariantesNombre,0)<>1 THEN 1 ELSE 0 END RevisarNotificado
FROM dbo.CargaPatricioGestiones g
LEFT JOIN dbo.CargaPatricioCausas c ON c.ClaveCausa=g.ClaveCausa
LEFT JOIN dbo.CargaPatricioNotificados n ON n.ClaveCausa=g.ClaveCausa AND n.Rut=g.Rut
WHERE c.EstadoCarga IS NULL OR c.EstadoCarga <> 'Consolidada'
 OR g.RutValido=0 OR ISNULL(n.VariantesNombre,0)<>1;
GO
IF (SELECT COUNT(*) FROM dbo.CargaPatricioGestiones)<>(SELECT COUNT(DISTINCT IdGestion) FROM dbo.JurigestCargaHistorial WHERE Receptor=N'Patricio E Bobadilla Cornejo')
 THROW 51001,'Revisar cardinalidad de gestiones',1;
COMMIT;
GO