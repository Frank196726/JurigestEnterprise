SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET NOCOUNT ON;
BEGIN TRY
 BEGIN TRAN;
 DECLARE @codigo int=117, @nombre nvarchar(150)=N'Nuevo Domicilio', @fecha datetime2=SYSUTCDATETIME();
 IF EXISTS(SELECT 1 FROM dbo.TiposDiligencia WITH(UPDLOCK,HOLDLOCK) WHERE
 (CodigoSistema=@codigo AND TRIM(Nombre)<>@nombre) OR (TRIM(Nombre)=@nombre AND ISNULL(CodigoSistema,0)<>@codigo))
 THROW 51000,'Conflicto de codigo o nombre en tipos',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.TiposDiligencia WHERE CodigoSistema=@codigo)
 BEGIN
 IF EXISTS(SELECT 1 FROM dbo.DiligenciasRealizadas WHERE CodigoTipoDiligencia=@codigo)
 OR EXISTS(SELECT 1 FROM dbo.Diligencias WHERE Tipo=@codigo)
 OR EXISTS(SELECT 1 FROM dbo.ModelosEstampe WHERE TipoDiligencia=@codigo)
 THROW 51001,'Codigo reservado por otro registro',1;
 INSERT dbo.TiposDiligencia(Id,Nombre,CodigoSistema,Activo,FechaCreacion) VALUES(NEWID(),@nombre,@codigo,1,@fecha);
 END;
 IF EXISTS(SELECT 1 FROM dbo.DiligenciasEncargadas WITH(UPDLOCK,HOLDLOCK) WHERE
 (CodigoTipoDiligencia=@codigo AND TRIM(Nombre)<>@nombre) OR (TRIM(Nombre)=@nombre AND ISNULL(CodigoTipoDiligencia,0)<>@codigo))
 THROW 51002,'Conflicto en encargos',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.DiligenciasEncargadas WHERE CodigoTipoDiligencia=@codigo)
 INSERT dbo.DiligenciasEncargadas(Id,Nombre,CodigoTipoDiligencia,Activo,FechaCreacion) VALUES(NEWID(),@nombre,@codigo,1,@fecha);
 IF (SELECT COUNT(*) FROM dbo.TiposDiligencia t JOIN dbo.DiligenciasEncargadas e ON e.CodigoTipoDiligencia=t.CodigoSistema
 WHERE t.CodigoSistema=@codigo AND t.Activo=1 AND e.Activo=1)<>1 THROW 51003,'Catalogo no disponible',1;
 COMMIT;
 SELECT @codigo Codigo;
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK;
 THROW;
END CATCH;
