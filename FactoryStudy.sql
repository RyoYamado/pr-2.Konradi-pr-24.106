/*
  Factory | Производство и логистика
  SQL Server. База FactoryStudy.

  Откройте весь файл в новом окне запроса SSMS и нажмите F5.
  Подключитесь к тому же экземпляру SQL Server, который указан в App.config.
  Если база отсутствует, для её создания нужны права CREATE DATABASE.
  В существующей базе Factory скрипт добавляет связь пользователя с сотрудником.
  Учётные записи и роли сохраняются. Выбор сотрудника доступен в разделе «Пользователи».
  Первый администратор создаётся при входе в приложение Factory.
*/

IF @@TRANCOUNT <> 0 OR (@@OPTIONS & 2) = 2
    THROW 51100, N'Откройте новое окно с отключёнными неявными транзакциями.', 1;

IF DB_ID(N'FactoryStudy') IS NULL
    EXEC (N'CREATE DATABASE [FactoryStudy]');
GO

USE [FactoryStudy];
GO

IF DB_NAME() <> N'FactoryStudy' OR @@TRANCOUNT <> 0 OR (@@OPTIONS & 2) = 2
    THROW 51101, N'Проверьте доступ к FactoryStudy и откройте новый сеанс без транзакций.', 1;

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET QUOTED_IDENTIFIER ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

BEGIN TRY
    BEGIN TRANSACTION;

    -- Приложение использует ту же блокировку при первом запуске.
    DECLARE @lockResult int;
    EXEC @lockResult = sys.sp_getapplock
        @Resource = N'FactorySetup', @LockMode = 'Exclusive',
        @LockOwner = 'Transaction', @LockTimeout = 15000;
    IF @lockResult < 0
        THROW 51102, N'Не удалось получить блокировку для настройки базы.', 1;

    IF EXISTS (SELECT 1 FROM sys.objects WHERE is_ms_shipped = 0)
    BEGIN
        -- Обновление существующей схемы. Сотрудник для старых записей остаётся не указан.
        IF OBJECT_ID(N'dbo.User', N'U') IS NULL OR OBJECT_ID(N'dbo.Employee', N'U') IS NULL
           OR OBJECT_ID(N'dbo.UserRole', N'U') IS NULL OR OBJECT_ID(N'dbo.InspectStage', N'P') IS NULL
           OR COL_LENGTH('dbo.User','PasswordHash') IS NULL OR COL_LENGTH('dbo.Employee','StaffCode') IS NULL
            THROW 51103, N'В выбранной базе другая схема. Обновление отменено.', 1;

        IF COL_LENGTH('dbo.User', 'EmployeeId') IS NULL
            EXEC (N'ALTER TABLE dbo.[User] ADD EmployeeId int NULL;');

        IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.User')
                       AND name = N'EmployeeId' AND user_type_id = TYPE_ID(N'int') AND is_nullable = 1)
            THROW 51104, N'В таблице User уже есть несовместимое поле EmployeeId.', 1;

        IF NOT EXISTS (
            SELECT 1
            FROM sys.foreign_key_columns k
            JOIN sys.foreign_keys f ON f.object_id = k.constraint_object_id
            WHERE k.parent_object_id = OBJECT_ID(N'dbo.User')
              AND COL_NAME(k.parent_object_id,k.parent_column_id) = N'EmployeeId'
              AND k.referenced_object_id = OBJECT_ID(N'dbo.Employee')
              AND COL_NAME(k.referenced_object_id,k.referenced_column_id) = N'Id'
              AND f.is_disabled = 0 AND f.is_not_trusted = 0 AND f.delete_referential_action = 0)
            EXEC (N'ALTER TABLE dbo.[User] WITH CHECK ADD CONSTRAINT FK_User_Employee
                    FOREIGN KEY (EmployeeId) REFERENCES dbo.Employee(Id);');

        COMMIT TRANSACTION;
        PRINT N'Связь User.EmployeeId с Employee.Id проверена. Данные сохранены.';
        RETURN;
    END;

    -- 1. Таблицы, связи, ограничения и индексы

    CREATE TABLE dbo.[Role] (
      Id int IDENTITY PRIMARY KEY,
      Title nvarchar(40) NOT NULL UNIQUE
    );

    CREATE TABLE dbo.Employee (
      Id int IDENTITY PRIMARY KEY,
      StaffCode nvarchar(32) NOT NULL UNIQUE,
      FullName nvarchar(140) NOT NULL,
      Position nvarchar(100) NOT NULL,
      Department nvarchar(100) NOT NULL,
      PayType nvarchar(30) NOT NULL CHECK(PayType IN (N'Почасовая',N'Оклад')),
      Rate decimal(18,2) NOT NULL CHECK(Rate>=0),
      Status nvarchar(30) NOT NULL CHECK(Status IN (N'Работает',N'Уволен'))
    );

    CREATE TABLE dbo.[User] (
      Id int IDENTITY PRIMARY KEY,
      Login nvarchar(60) NOT NULL UNIQUE,
      Salt binary(16) NOT NULL,
      PasswordHash binary(32) NOT NULL,
      Enabled bit NOT NULL DEFAULT 1,
      EmployeeId int NULL CONSTRAINT FK_User_Employee REFERENCES dbo.Employee(Id)
    );

    CREATE TABLE dbo.UserRole (
      UserId int NOT NULL REFERENCES dbo.[User](Id),
      RoleId int NOT NULL REFERENCES dbo.[Role](Id),
      PRIMARY KEY(UserId,RoleId)
    );

    CREATE TABLE dbo.Product (
      Id int IDENTITY PRIMARY KEY,
      Sku nvarchar(40) NOT NULL UNIQUE,
      Title nvarchar(120) NOT NULL,
      Category nvarchar(80) NOT NULL,
      Description nvarchar(500) NOT NULL,
      Unit nvarchar(16) NOT NULL,
      Status nvarchar(30) NOT NULL CHECK(Status IN (N'Активен',N'Снят с производства'))
    );

    CREATE TABLE dbo.Material (
      Id int IDENTITY PRIMARY KEY,
      Code nvarchar(40) NOT NULL UNIQUE,
      Title nvarchar(120) NOT NULL,
      Kind nvarchar(30) NOT NULL CHECK(Kind IN (N'Сырьё',N'Комплектующее')),
      Unit nvarchar(16) NOT NULL,
      MinQty decimal(18,3) NOT NULL CHECK(MinQty>=0),
      Price decimal(18,2) NOT NULL CHECK(Price>=0)
    );

    CREATE TABLE dbo.Supplier (
      Id int IDENTITY PRIMARY KEY,
      Inn varchar(12) NOT NULL UNIQUE CHECK(LEN(Inn) IN (10,12) AND Inn NOT LIKE '%[^0-9]%'),
      Title nvarchar(120) NOT NULL,
      Contacts nvarchar(200) NOT NULL,
      Rating int NOT NULL CHECK(Rating BETWEEN 1 AND 5),
      Terms nvarchar(200) NOT NULL
    );

    CREATE TABLE dbo.SupplierOffer (
      Id int IDENTITY PRIMARY KEY,
      SupplierId int NOT NULL REFERENCES dbo.Supplier(Id),
      MaterialId int NOT NULL REFERENCES dbo.Material(Id),
      LeadDays int NOT NULL CHECK(LeadDays BETWEEN 0 AND 3650),
      MinQty decimal(18,3) NOT NULL CHECK(MinQty>0),
      Price decimal(18,2) NOT NULL CHECK(Price>=0),
      Discount decimal(5,2) NOT NULL CHECK(Discount BETWEEN 0 AND 100),
      UNIQUE (SupplierId,MaterialId)
    );

    CREATE TABLE dbo.Qualification (
      Id int IDENTITY PRIMARY KEY,
      Title nvarchar(80) NOT NULL UNIQUE
    );

    CREATE TABLE dbo.EmployeeQualification (
      Id int IDENTITY PRIMARY KEY,
      EmployeeId int NOT NULL REFERENCES dbo.Employee(Id),
      QualificationId int NOT NULL REFERENCES dbo.Qualification(Id),
      UNIQUE(EmployeeId,QualificationId)
    );

    CREATE TABLE dbo.Equipment (
      Id int IDENTITY PRIMARY KEY,
      InventoryNo nvarchar(40) NOT NULL UNIQUE,
      Model nvarchar(120) NOT NULL,
      Kind nvarchar(80) NOT NULL,
      Specs nvarchar(300) NOT NULL,
      InService date NOT NULL,
      Status nvarchar(24) NOT NULL CHECK(Status IN (N'В работе',N'В ремонте',N'На ТО',N'Списано'))
    );

    CREATE TABLE dbo.Maintenance (
      Id int IDENTITY PRIMARY KEY,
      EquipmentId int NOT NULL REFERENCES dbo.Equipment(Id),
      FromDate date NOT NULL,
      ToDate date NOT NULL,
      Details nvarchar(250) NOT NULL,
      CHECK(ToDate>=FromDate)
    );

    CREATE TABLE dbo.BillOfMaterials (
      Id int IDENTITY PRIMARY KEY,
      ProductId int NOT NULL REFERENCES dbo.Product(Id),
      MaterialId int NOT NULL REFERENCES dbo.Material(Id),
      Qty decimal(18,3) NOT NULL CHECK(Qty>0),
      UNIQUE(ProductId,MaterialId)
    );

    CREATE TABLE dbo.TechRoute (
      Id int IDENTITY PRIMARY KEY,
      ProductId int NOT NULL REFERENCES dbo.Product(Id),
      Title nvarchar(120) NOT NULL,
      UNIQUE(ProductId,Title)
    );

    CREATE TABLE dbo.TechOperation (
      Id int IDENTITY PRIMARY KEY,
      RouteId int NOT NULL REFERENCES dbo.TechRoute(Id),
      StepNo int NOT NULL CHECK(StepNo>0),
      Title nvarchar(120) NOT NULL,
      QualificationId int NOT NULL REFERENCES dbo.Qualification(Id),
      EquipmentKind nvarchar(80) NOT NULL,
      UNIQUE(RouteId,StepNo)
    );

    CREATE TABLE dbo.Warehouse (
      Id int IDENTITY PRIMARY KEY,
      Title nvarchar(100) NOT NULL UNIQUE,
      Kind nvarchar(24) NOT NULL CHECK(Kind IN (N'Основной',N'Временный',N'Брак'))
    );

    CREATE TABLE dbo.StockBalance (
      WarehouseId int NOT NULL REFERENCES dbo.Warehouse(Id),
      MaterialId int NOT NULL REFERENCES dbo.Material(Id),
      Qty decimal(18,3) NOT NULL CHECK(Qty>=0),
      PRIMARY KEY(WarehouseId,MaterialId)
    );

    CREATE TABLE dbo.PurchaseOrder (
      Id int IDENTITY PRIMARY KEY,
      OfferId int NOT NULL REFERENCES dbo.SupplierOffer(Id),
      Qty decimal(18,3) NOT NULL CHECK(Qty>0),
      UnitPrice decimal(18,2) NOT NULL CHECK(UnitPrice>=0),
      CreatedOn date NOT NULL DEFAULT GETDATE(),
      ExpectedOn date NOT NULL
    );

    CREATE TABLE dbo.PurchaseReceipt (
      Id int IDENTITY PRIMARY KEY,
      PurchaseId int NOT NULL REFERENCES dbo.PurchaseOrder(Id),
      WarehouseId int NOT NULL REFERENCES dbo.Warehouse(Id),
      RejectWarehouseId int NOT NULL REFERENCES dbo.Warehouse(Id),
      ReceivedAt datetime2 NOT NULL DEFAULT SYSDATETIME(),
      GoodQty decimal(18,3) NOT NULL CHECK(GoodQty>=0),
      BadQty decimal(18,3) NOT NULL CHECK(BadQty>=0),
      CHECK(GoodQty+BadQty>0 AND WarehouseId<>RejectWarehouseId)
    );

    CREATE TABLE dbo.ProductionOrder (
      Id int IDENTITY PRIMARY KEY,
      Client nvarchar(160) NOT NULL,
      RouteId int NOT NULL REFERENCES dbo.TechRoute(Id),
      Qty int NOT NULL CHECK(Qty>0),
      Priority int NOT NULL CHECK(Priority BETWEEN 1 AND 5),
      Deadline date NOT NULL,
      Status nvarchar(40) NOT NULL DEFAULT N'Запланирован'
        CHECK(Status IN (N'Запланирован',N'В работе',N'На контроле качества',N'Готов к отгрузке',
                         N'Отгружен',N'Приостановлен',N'Отменён',N'Возврат на доработку')),
      BeforePause nvarchar(40) NULL
    );
    -- Снимок потребности сохраняется, даже если впоследствии норматив изменится.

    CREATE TABLE dbo.ProductionNeed (
      OrderId int NOT NULL REFERENCES dbo.ProductionOrder(Id),
      MaterialId int NOT NULL REFERENCES dbo.Material(Id),
      Qty decimal(18,3) NOT NULL CHECK(Qty>0),
      PRIMARY KEY(OrderId,MaterialId)
    );

    CREATE TABLE dbo.ProductionIssue (
      OrderId int PRIMARY KEY REFERENCES dbo.ProductionOrder(Id),
      WarehouseId int NOT NULL REFERENCES dbo.Warehouse(Id),
      IssuedAt datetime2 NOT NULL DEFAULT SYSDATETIME()
    );

    CREATE TABLE dbo.ProductionStage (
      Id int IDENTITY PRIMARY KEY,
      OrderId int NOT NULL REFERENCES dbo.ProductionOrder(Id),
      OperationId int NOT NULL REFERENCES dbo.TechOperation(Id),
      EmployeeId int NULL REFERENCES dbo.Employee(Id),
      EquipmentId int NULL REFERENCES dbo.Equipment(Id),
      Status nvarchar(24) NOT NULL DEFAULT N'Ожидает'
        CHECK(Status IN (N'Ожидает',N'В работе',N'Контроль',N'Доработка',N'Готов',N'Отменён')),
      UNIQUE(OrderId,OperationId)
    );

    CREATE UNIQUE INDEX UX_StageMachine ON dbo.ProductionStage(EquipmentId) WHERE Status=N'В работе';

    CREATE UNIQUE INDEX UX_StageWorker ON dbo.ProductionStage(EmployeeId) WHERE Status=N'В работе';

    CREATE TABLE dbo.QualityDefect (
      Id int IDENTITY PRIMARY KEY,
      StageId int NOT NULL REFERENCES dbo.ProductionStage(Id),
      Qty int NOT NULL CHECK(Qty>0),
      Reason nvarchar(300) NOT NULL,
      FoundAt datetime2 NOT NULL DEFAULT SYSDATETIME(),
      FixedAt datetime2 NULL
    );

    CREATE TABLE dbo.WorkLog (
      Id int IDENTITY PRIMARY KEY,
      StageId int NOT NULL REFERENCES dbo.ProductionStage(Id),
      EmployeeId int NOT NULL REFERENCES dbo.Employee(Id),
      Hours decimal(8,2) NOT NULL CHECK(Hours>0),
      LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME()
    );

    CREATE TABLE dbo.EquipmentUsageLog (
      Id int IDENTITY PRIMARY KEY,
      StageId int NOT NULL REFERENCES dbo.ProductionStage(Id),
      EquipmentId int NOT NULL REFERENCES dbo.Equipment(Id),
      Hours decimal(8,2) NOT NULL CHECK(Hours>0),
      LoggedAt datetime2 NOT NULL DEFAULT SYSDATETIME()
    );

    -- 2. Хранимые процедуры
    -- Каждый CREATE PROCEDURE выполняется в отдельном пакете внутри общей транзакции.

    EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.PlacePurchase @OfferId int, @Qty decimal(18,3)
    AS
    BEGIN
      SET NOCOUNT ON;
      INSERT dbo.PurchaseOrder(OfferId,Qty,UnitPrice,ExpectedOn)
        SELECT Id,@Qty,ROUND(Price*(1-Discount/100.0),2),DATEADD(day,LeadDays,GETDATE())
        FROM dbo.SupplierOffer WHERE Id=@OfferId AND @Qty>=MinQty;
      IF @@ROWCOUNT=0 THROW 51000,N''Проверьте предложение и минимальную партию.'',1;
    END;';

    EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.ReceivePurchase
      @PurchaseId int, @WarehouseId int, @RejectWarehouseId int,
      @GoodQty decimal(18,3), @BadQty decimal(18,3)
    AS
    BEGIN
      SET NOCOUNT ON;
      SET XACT_ABORT ON;
      BEGIN TRANSACTION;
      DECLARE @material int, @ordered decimal(18,3);
      SELECT @ordered=p.Qty,@material=o.MaterialId
      FROM dbo.PurchaseOrder p WITH (UPDLOCK,HOLDLOCK)
      JOIN dbo.SupplierOffer o ON o.Id=p.OfferId WHERE p.Id=@PurchaseId;
      IF @ordered IS NULL OR @GoodQty<0 OR @BadQty<0 OR @GoodQty+@BadQty<=0
        THROW 51001,N''Выберите закупку и введите положительную сумму количеств.'',1;
      IF @GoodQty+@BadQty + (SELECT CAST(ISNULL(SUM(GoodQty+BadQty),0) AS decimal(18,3))
          FROM dbo.PurchaseReceipt WHERE PurchaseId=@PurchaseId)>@ordered
        THROW 51002,N''Поступление превышает остаток заказа.'',1;
      IF NOT EXISTS (SELECT 1 FROM dbo.Warehouse WHERE Id=@WarehouseId AND Kind<>N''Брак'')
         OR NOT EXISTS (SELECT 1 FROM dbo.Warehouse WHERE Id=@RejectWarehouseId AND Kind=N''Брак'')
        THROW 51003,N''Проверьте назначение складов.'',1;

      INSERT dbo.PurchaseReceipt(PurchaseId,WarehouseId,RejectWarehouseId,GoodQty,BadQty)
        VALUES(@PurchaseId,@WarehouseId,@RejectWarehouseId,@GoodQty,@BadQty);
      DECLARE @incoming TABLE (WarehouseId int PRIMARY KEY, Qty decimal(18,3));
      IF @GoodQty>0 INSERT @incoming VALUES(@WarehouseId,@GoodQty);
      IF @BadQty>0 INSERT @incoming VALUES(@RejectWarehouseId,@BadQty);
      INSERT dbo.StockBalance(WarehouseId,MaterialId,Qty)
        SELECT i.WarehouseId,@material,0 FROM @incoming i
        WHERE NOT EXISTS (SELECT 1 FROM dbo.StockBalance WITH (UPDLOCK,HOLDLOCK)
                          WHERE WarehouseId=i.WarehouseId AND MaterialId=@material);
      UPDATE b SET Qty=b.Qty+i.Qty
      FROM dbo.StockBalance b JOIN @incoming i ON i.WarehouseId=b.WarehouseId
      WHERE b.MaterialId=@material;
      COMMIT;
    END;';

    EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.PlanProduction
      @Client nvarchar(160), @RouteId int, @Qty int, @Priority int, @Deadline date
    AS
    BEGIN
      SET NOCOUNT ON;
      SET XACT_ABORT ON;
      BEGIN TRANSACTION;
      DECLARE @product int,@orderId int;
      SELECT @product=p.Id FROM dbo.Product p JOIN dbo.TechRoute r ON r.ProductId=p.Id
        WHERE r.Id=@RouteId AND p.Status=N''Активен'';
      IF @product IS NULL OR @Qty<=0 OR @Priority NOT BETWEEN 1 AND 5
        THROW 51004,N''Проверьте продукцию, объём заказа и приоритет от 1 до 5.'',1;
      INSERT dbo.ProductionOrder(Client,RouteId,Qty,Priority,Deadline)
        VALUES(@Client,@RouteId,@Qty,@Priority,@Deadline);
      SET @orderId=CONVERT(int,SCOPE_IDENTITY());
      INSERT dbo.ProductionNeed(OrderId,MaterialId,Qty)
        SELECT @orderId,MaterialId,Qty*@Qty FROM dbo.BillOfMaterials WHERE ProductId=@product;
      IF @@ROWCOUNT=0 THROW 51005,N''Сначала заполните состав изделия.'',1;
      INSERT dbo.ProductionStage(OrderId,OperationId)
        SELECT @orderId,Id FROM dbo.TechOperation WHERE RouteId=@RouteId;
      IF @@ROWCOUNT=0 THROW 51006,N''В маршрут нужно добавить операции.'',1;
      COMMIT;
    END;';

    EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.StartProduction @OrderId int,@WarehouseId int
    AS
    BEGIN
      SET NOCOUNT ON;
      SET XACT_ABORT ON;
      BEGIN TRANSACTION;
      IF NOT EXISTS (SELECT 1 FROM dbo.ProductionOrder WITH (UPDLOCK,HOLDLOCK)
                     WHERE Id=@OrderId AND Status=N''Запланирован'')
        THROW 51007,N''Запустить можно только запланированный заказ.'',1;
      IF NOT EXISTS (SELECT 1 FROM dbo.Warehouse WHERE Id=@WarehouseId AND Kind<>N''Брак'')
        THROW 51008,N''Нужен склад годных материалов.'',1;
      IF EXISTS (SELECT 1 FROM dbo.ProductionNeed n
          LEFT JOIN dbo.StockBalance b WITH (UPDLOCK,HOLDLOCK)
            ON b.WarehouseId=@WarehouseId AND b.MaterialId=n.MaterialId
          WHERE n.OrderId=@OrderId AND ISNULL(b.Qty,0)<n.Qty)
        THROW 51009,N''Недостаточно материалов на складе. Проверьте раздел «Потребность».'',1;
      UPDATE b SET Qty=b.Qty-n.Qty
        FROM dbo.StockBalance b JOIN dbo.ProductionNeed n ON n.MaterialId=b.MaterialId
        WHERE n.OrderId=@OrderId AND b.WarehouseId=@WarehouseId;
      INSERT dbo.ProductionIssue(OrderId,WarehouseId) VALUES(@OrderId,@WarehouseId);
      UPDATE dbo.ProductionOrder SET Status=N''В работе'' WHERE Id=@OrderId;
      COMMIT;
    END;';

    EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.ChangeOrder @OrderId int, @Action nvarchar(32)
    AS
    BEGIN
      SET NOCOUNT ON;
      SET XACT_ABORT ON;
      BEGIN TRANSACTION;
      DECLARE @state nvarchar(40);
      SELECT @state=Status FROM dbo.ProductionOrder WITH (UPDLOCK,HOLDLOCK) WHERE Id=@OrderId;
      IF @Action=N''Приостановить'' AND @state IN (N''Запланирован'',N''В работе'',N''На контроле качества'',N''Возврат на доработку'',N''Готов к отгрузке'')
        UPDATE dbo.ProductionOrder SET BeforePause=Status,Status=N''Приостановлен'' WHERE Id=@OrderId;
      ELSE IF @Action=N''Возобновить'' AND @state=N''Приостановлен''
        UPDATE dbo.ProductionOrder SET Status=BeforePause,BeforePause=NULL WHERE Id=@OrderId;
      ELSE IF @Action=N''Отгрузить'' AND @state=N''Готов к отгрузке''
        UPDATE dbo.ProductionOrder SET Status=N''Отгружен'' WHERE Id=@OrderId;
      ELSE IF @Action=N''Отменить'' AND @state NOT IN (N''Отменён'',N''Отгружен'')
      BEGIN
        -- После запуска сырьё уже выдано в цех. Автоматический возврат исказил бы остатки.
        UPDATE dbo.ProductionStage SET Status=N''Отменён'' WHERE OrderId=@OrderId AND Status<>N''Готов'';
        UPDATE dbo.ProductionOrder SET Status=N''Отменён'',BeforePause=NULL WHERE Id=@OrderId;
      END
      ELSE THROW 51010,N''Этот переход недоступен для текущего статуса заказа.'',1;
      COMMIT;
    END;';

    EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.AssignStage @StageId int,@EmployeeId int,@EquipmentId int
    AS
    BEGIN
      SET NOCOUNT ON;
      SET XACT_ABORT ON;
      BEGIN TRANSACTION;
      DECLARE @orderId int,@step int,@skill int,@kind nvarchar(80),@today date=GETDATE();
      SELECT @orderId=s.OrderId,@step=t.StepNo,@skill=t.QualificationId,@kind=t.EquipmentKind
        FROM dbo.ProductionStage s WITH (UPDLOCK,HOLDLOCK)
        JOIN dbo.TechOperation t ON t.Id=s.OperationId
        JOIN dbo.ProductionOrder p WITH (UPDLOCK,HOLDLOCK) ON p.Id=s.OrderId
        WHERE s.Id=@StageId AND s.Status IN (N''Ожидает'',N''Доработка'')
        AND p.Status IN (N''В работе'',N''Возврат на доработку'');
      IF @orderId IS NULL THROW 51011,N''Запустите заказ или выберите ожидающий этап.'',1;
      IF EXISTS (SELECT 1 FROM dbo.ProductionStage s JOIN dbo.TechOperation t ON t.Id=s.OperationId
                 WHERE s.OrderId=@orderId AND t.StepNo<@step AND s.Status<>N''Готов'')
        THROW 51012,N''Сначала завершите предыдущие операции и контроль.'',1;
      IF NOT EXISTS (SELECT 1 FROM dbo.Employee e JOIN dbo.EmployeeQualification q ON q.EmployeeId=e.Id
                     WHERE e.Id=@EmployeeId AND e.Status=N''Работает'' AND q.QualificationId=@skill)
        THROW 51013,N''Сотрудник недоступен или нет нужной квалификации.'',1;
      IF NOT EXISTS (SELECT 1 FROM dbo.Equipment WHERE Id=@EquipmentId AND Status=N''В работе''
                     AND Kind=@kind AND InService<=@today)
         OR EXISTS (SELECT 1 FROM dbo.Maintenance WHERE EquipmentId=@EquipmentId AND @today BETWEEN FromDate AND ToDate)
        THROW 51014,N''Проверьте тип, статус, дату ввода и график ТО оборудования.'',1;
      IF EXISTS (SELECT 1 FROM dbo.ProductionStage WHERE Status=N''В работе''
                 AND (EmployeeId=@EmployeeId OR EquipmentId=@EquipmentId))
        THROW 51015,N''Оборудование или сотрудник заняты на другом этапе.'',1;
      UPDATE dbo.ProductionStage SET EmployeeId=@EmployeeId,EquipmentId=@EquipmentId,Status=N''В работе'' WHERE Id=@StageId;
      UPDATE dbo.ProductionOrder SET Status=N''В работе'' WHERE Id=@orderId;
      COMMIT;
    END;';

    EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.FinishStage @StageId int,@Labor decimal(8,2),@Machine decimal(8,2)
    AS
    BEGIN
      SET NOCOUNT ON;
      SET XACT_ABORT ON;
      BEGIN TRANSACTION;
      DECLARE @orderId int,@emp int,@eq int;
      SELECT @orderId=s.OrderId,@emp=s.EmployeeId,@eq=s.EquipmentId
        FROM dbo.ProductionStage s WITH (UPDLOCK,HOLDLOCK)
        JOIN dbo.ProductionOrder p WITH (UPDLOCK,HOLDLOCK) ON p.Id=s.OrderId
        WHERE s.Id=@StageId AND s.Status=N''В работе'' AND p.Status=N''В работе'';
      IF @orderId IS NULL OR @Labor<=0 OR @Machine<=0
        THROW 51016,N''Выберите этап в работе и укажите фактические часы.'',1;
      INSERT dbo.WorkLog(StageId,EmployeeId,Hours) VALUES(@StageId,@emp,@Labor);
      INSERT dbo.EquipmentUsageLog(StageId,EquipmentId,Hours) VALUES(@StageId,@eq,@Machine);
      UPDATE dbo.ProductionStage SET Status=N''Контроль'' WHERE Id=@StageId;
      UPDATE dbo.ProductionOrder SET Status=N''На контроле качества'' WHERE Id=@orderId;
      COMMIT;
    END;';

    EXEC sys.sp_executesql N'CREATE PROCEDURE dbo.InspectStage @StageId int,@Bad int,@Reason nvarchar(300)
    AS
    BEGIN
      SET NOCOUNT ON;
      SET XACT_ABORT ON;
      BEGIN TRANSACTION;
      DECLARE @orderId int,@qty int;
      SELECT @orderId=s.OrderId,@qty=p.Qty FROM dbo.ProductionStage s WITH (UPDLOCK,HOLDLOCK)
        JOIN dbo.ProductionOrder p WITH (UPDLOCK,HOLDLOCK) ON p.Id=s.OrderId
        WHERE s.Id=@StageId AND s.Status=N''Контроль'' AND p.Status=N''На контроле качества'';
      IF @orderId IS NULL OR @Bad<0 OR @Bad>@qty
        THROW 51017,N''Проверьте статус контроля и количество бракованных изделий.'',1;
      IF @Bad>0
      BEGIN
        IF LEN(LTRIM(RTRIM(ISNULL(@Reason,N''''))))=0 THROW 51018,N''Укажите причину брака.'',1;
        INSERT dbo.QualityDefect(StageId,Qty,Reason) VALUES(@StageId,@Bad,@Reason);
        UPDATE dbo.ProductionStage SET Status=N''Доработка'' WHERE Id=@StageId;
        UPDATE dbo.ProductionOrder SET Status=N''Возврат на доработку'' WHERE Id=@orderId;
      END
      ELSE
      BEGIN
        UPDATE dbo.QualityDefect SET FixedAt=SYSDATETIME() WHERE StageId=@StageId AND FixedAt IS NULL;
        UPDATE dbo.ProductionStage SET Status=N''Готов'' WHERE Id=@StageId;
        UPDATE dbo.ProductionOrder SET Status=CASE WHEN EXISTS(
           SELECT 1 FROM dbo.ProductionStage WHERE OrderId=@orderId AND Status<>N''Готов'')
           THEN N''В работе'' ELSE N''Готов к отгрузке'' END WHERE Id=@orderId;
      END
      COMMIT;
    END;';

    -- 3. Справочники, закупки, остатки и пример производственного заказа

    -- Начальные данные для новой базы. Все примеры вымышлены.
    INSERT dbo.[Role](Title) VALUES(N'Администратор'),(N'Снабжение'),(N'Производство'),(N'Контроль качества'),(N'Наблюдатель');
    INSERT dbo.Warehouse(Title,Kind) VALUES
     (N'Центральный',N'Основной'),(N'Участок приёмки',N'Временный'),(N'Изолятор брака',N'Брак');
    INSERT dbo.Product(Sku,Title,Category,Description,Unit,Status)
     VALUES(N'ST-01',N'Стол «Линия»',N'Мебель',N'Стол с дубовой столешницей',N'шт.',N'Активен');
    INSERT dbo.Material(Code,Title,Kind,Unit,MinQty,Price) VALUES
     (N'M-01',N'Щит дубовый',N'Сырьё',N'м²',5,1750),(N'M-02',N'Опора стальная',N'Комплектующее',N'шт.',20,380);
    INSERT dbo.Supplier(Inn,Title,Contacts,Rating,Terms) VALUES
     ('7700000001',N'Древесные плиты',N'sales@wood.example',5,N'Оплата при получении'),
     ('7700000002',N'Мебельная фурнитура',N'info@parts.example',4,N'Аванс 30%');
    INSERT dbo.SupplierOffer(SupplierId,MaterialId,LeadDays,MinQty,Price,Discount)
     VALUES(1,1,5,5,1700,3),(2,2,2,10,360,0),(2,1,3,10,1800,5);
    INSERT dbo.Employee(StaffCode,FullName,Position,Department,PayType,Rate,Status)
     VALUES(N'001',N'Ильин Алексей Олегович',N'Мастер',N'Цех № 1',N'Почасовая',540,N'Работает'),
           (N'002',N'Орлова Анна Игоревна',N'Технолог',N'Цех № 1',N'Оклад',80000,N'Работает');
    INSERT dbo.Qualification(Title) VALUES(N'Обработка дерева'),(N'Сборка мебели'),(N'Испытания'),(N'Упаковка');
    INSERT dbo.EmployeeQualification(EmployeeId,QualificationId) VALUES(1,1),(1,2),(2,3),(2,4);
    INSERT dbo.Equipment(InventoryNo,Model,Kind,Specs,InService,Status) VALUES
     (N'Ц-01',N'Распил 1600',N'Пила',N'1,6 кВт','20230110',N'В работе'),
     (N'Ц-02',N'Стол монтажный',N'Верстак',N'2000 × 1000 мм','20230212',N'В работе'),
     (N'Ц-03',N'Стенд нагрузки',N'Стенд',N'До 250 кг','20230212',N'В работе'),
     (N'Ц-04',N'Укладчик',N'Упаковщик',N'До 20 шт./ч','20230212',N'В работе');
    INSERT dbo.Maintenance(EquipmentId,FromDate,ToDate,Details)
     VALUES(1,DATEADD(day,30,GETDATE()),DATEADD(day,31,GETDATE()),N'Проверка привода');
    INSERT dbo.BillOfMaterials(ProductId,MaterialId,Qty) VALUES(1,1,1.5),(1,2,4);
    INSERT dbo.TechRoute(ProductId,Title) VALUES(1,N'Серийный');
    INSERT dbo.TechOperation(RouteId,StepNo,Title,QualificationId,EquipmentKind)
     VALUES(1,1,N'Заготовка',1,N'Пила'),(1,2,N'Сборка',2,N'Верстак'),
           (1,3,N'Тестирование',3,N'Стенд'),(1,4,N'Упаковка',4,N'Упаковщик');
    EXEC dbo.PlacePurchase 1,20;
    EXEC dbo.ReceivePurchase 1,1,3,15,1;
    EXEC dbo.PlacePurchase 2,50;
    EXEC dbo.ReceivePurchase 2,1,3,50,0;
    DECLARE @due date=DATEADD(day,14,GETDATE());
    EXEC dbo.PlanProduction N'Студия «Пример»',1,5,4,@due;

    COMMIT TRANSACTION;
    PRINT N'База FactoryStudy готова. Запустите Factory и создайте администратора.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
