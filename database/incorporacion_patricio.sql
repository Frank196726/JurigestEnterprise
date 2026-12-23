-- Tras consolidar_carga_patricio.sql y clasificar_notificados.sql.
SET XACT_ABORT ON;
BEGIN TRAN;
IF OBJECT_ID('dbo.CargaPatricioPanel','V') IS NULL THROW 51000,'Falta preparar la carga',1;
IF OBJECT_ID('dbo.JurigestVinculoHistorico','U') IS NULL
 CREATE TABLE dbo.JurigestVinculoHistorico(
 IdGestion varchar(80) NOT NULL PRIMARY KEY,
 VersionId bigint NOT NULL UNIQUE REFERENCES dbo.JurigestCargaHistorial(VersionId),
 TribunalId uniqueidentifier NOT NULL,Rit nvarchar(60) NOT NULL,Revision int NOT NULL,
 CausaId uniqueidentifier NOT NULL,DiligenciaId uniqueidentifier NOT NULL UNIQUE,
 NumeroReciboOrigen nvarchar(100) NULL,FechaImportacionUTC datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 Usuario sysname NOT NULL DEFAULT ORIGINAL_LOGIN(),
 FOREIGN KEY(TribunalId,Rit,Revision) REFERENCES dbo.CargaPatricioClasificacion(TribunalId,Rit,Revision));
IF OBJECT_ID('dbo.JurigestIncorporaciones','U') IS NULL
 CREATE TABLE dbo.JurigestIncorporaciones(
 CausaId uniqueidentifier NOT NULL PRIMARY KEY,Lote uniqueidentifier NOT NULL,
 TribunalId uniqueidentifier NOT NULL,Rit nvarchar(60) NOT NULL,Revision int NOT NULL,
 UsuarioId uniqueidentifier NOT NULL,FechaUTC datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 Gestiones int NOT NULL,Partes int NOT NULL,
 UNIQUE(TribunalId,Rit),
 FOREIGN KEY(TribunalId,Rit,Revision) REFERENCES dbo.CargaPatricioClasificacion(TribunalId,Rit,Revision));
-- Las filas originales son inmutables. Cada corrección se aplica solo a su versión de origen.
IF OBJECT_ID('dbo.JurigestCorreccionesCarga','U') IS NULL
BEGIN
 CREATE TABLE dbo.JurigestCorreccionesCarga(
  Id bigint IDENTITY PRIMARY KEY,
  VersionId bigint NOT NULL REFERENCES dbo.JurigestCargaHistorial(VersionId),
  TribunalId uniqueidentifier NOT NULL, Rit nvarchar(60) NOT NULL, Revision int NOT NULL,
  EncargoAnterior date NULL, EjecucionAnterior date NULL, ResultadoAnterior nvarchar(4000) NULL,
  Encargo date NOT NULL, Ejecucion date NULL, Resultado nvarchar(200) NULL,
  UsuarioId uniqueidentifier NOT NULL, FechaUTC datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
  CHECK (Ejecucion IS NULL OR Ejecucion>=Encargo),
  CHECK ((Ejecucion IS NULL AND Resultado IS NULL) OR (Ejecucion IS NOT NULL AND Resultado IS NOT NULL AND LEN(Resultado)>0)),
  FOREIGN KEY(TribunalId,Rit,Revision) REFERENCES dbo.CargaPatricioClasificacion(TribunalId,Rit,Revision));
 CREATE INDEX IX_CorreccionesCarga_Version ON dbo.JurigestCorreccionesCarga(VersionId,Id DESC);
END;
IF OBJECT_ID('dbo.JurigestVinculosEncargo','U') IS NULL
BEGIN
 CREATE TABLE dbo.JurigestVinculosEncargo(
  Id bigint IDENTITY PRIMARY KEY, TribunalId uniqueidentifier NOT NULL,
  Rit nvarchar(60) NOT NULL, Revision int NOT NULL, VersionOrigen bigint NOT NULL,
  Texto nvarchar(max) NOT NULL, EncargoId uniqueidentifier NOT NULL,
  Nombre nvarchar(max) NOT NULL, Codigo int NOT NULL,
  UsuarioId uniqueidentifier NOT NULL, FechaUTC datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
  FOREIGN KEY(TribunalId,Rit,Revision) REFERENCES dbo.CargaPatricioClasificacion(TribunalId,Rit,Revision));
 CREATE INDEX IX_VinculosEncargo_Causa ON dbo.JurigestVinculosEncargo(TribunalId,Rit,VersionOrigen,Id DESC);
END;
COMMIT;
