SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.CargaPatricioGestiones','V') IS NULL THROW 51000,'Falta consolidar la carga',1;
IF OBJECT_ID('dbo.CargaPatricioClasificacion','U') IS NULL
CREATE TABLE dbo.CargaPatricioClasificacion(
 TribunalId uniqueidentifier NOT NULL,
 Rit nvarchar(60) NOT NULL,
 Revision int NOT NULL CHECK(Revision>0),
 VersionOrigen bigint NOT NULL,
 UsuarioId uniqueidentifier NOT NULL,
 FechaUTC datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 Decisiones nvarchar(max) NOT NULL CHECK(ISJSON(Decisiones)=1),
 PRIMARY KEY(TribunalId,Rit,Revision)
);
GO
CREATE OR ALTER VIEW dbo.CargaPatricioPanel AS
WITH Personas AS (
 SELECT TribunalId,Rit,Tribunal,Rut,NombreNotificado,Caratula,MAX(VersionId) AS Ultima
 FROM dbo.CargaPatricioGestiones WHERE ClaveCausa IS NOT NULL AND RutValido=1
 GROUP BY TribunalId,Rit,Tribunal,Rut,NombreNotificado,Caratula
)
SELECT p.TribunalId,p.Rit,p.Tribunal,p.Rut,p.NombreNotificado,p.Caratula,
 MAX(p.Ultima) OVER(PARTITION BY p.TribunalId,p.Rit) VersionOrigen,
 ISNULL(h.Revision,0) Revision,h.Decisiones,h.VersionOrigen VersionGuardada,
 CONVERT(bit,CASE WHEN c.Id IS NULL THEN 0 ELSE 1 END) Existente
FROM Personas p
LEFT JOIN dbo.Causas c ON c.Rit=p.Rit AND c.Tribunal=p.Tribunal
OUTER APPLY (SELECT TOP(1) Revision,Decisiones,VersionOrigen FROM dbo.CargaPatricioClasificacion x
 WHERE x.TribunalId=p.TribunalId AND x.Rit=p.Rit ORDER BY Revision DESC) h;
GO
COMMIT;
GO