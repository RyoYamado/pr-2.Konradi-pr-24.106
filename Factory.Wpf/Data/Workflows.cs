using System.Collections.Generic;
using static Factory.Account;

namespace Factory
{
    internal static partial class Sections
    {
        internal static IEnumerable<Section> All(Account account)
        {
            const string prod = "Производство", supply = "Снабжение", log = "Журналы";
            yield return new Section(prod, "Заказы", "Приоритет 5 — самый высокий. Для запуска выберите заказ и склад.",
                @"SELECT o.Id [№],o.Client [Клиент],p.Title [Продукция],o.Qty [Кол-во],o.Priority [Приоритет],
                  o.Deadline [Срок],o.Status [Статус],r.Title [Маршрут],w.Title [Склад выдачи]
                  FROM dbo.ProductionOrder o JOIN dbo.TechRoute r ON r.Id=o.RouteId JOIN dbo.Product p ON p.Id=r.ProductId
                  LEFT JOIN dbo.ProductionIssue i ON i.OrderId=o.Id LEFT JOIN dbo.Warehouse w ON w.Id=i.WarehouseId
                  ORDER BY CASE WHEN o.Status IN(N'Отгружен',N'Отменён') THEN 1 ELSE 0 END,o.Priority DESC,o.Deadline,o.Id",
                new Operation("Новый заказ",FactoryRole,false,"EXEC dbo.PlanProduction @p0,@p1,@p2,@p3,@p4",
                    F("Client","Клиент"),Ref("Route","Продукция и маршрут",Route+" WHERE p.Status=N'Активен'"),
                    F("Qty","Количество","int","1"),F("Priority","Приоритет от 1 до 5","int","3"),F("Deadline","Срок","date")),
                new Operation("Запустить",FactoryRole,true,"EXEC dbo.StartProduction @p0,@p1",Ref("Warehouse","Склад для списания материалов",Store)),
                new Operation("Изменить статус",FactoryRole,true,"EXEC dbo.ChangeOrder @p0,@p1",
                    Pick("Action","Действие","Приостановить|Возобновить|Отгрузить|Отменить")));

            yield return new Section(prod,"Этапы", "Назначьте ресурсы по порядку операций. После выполнения передайте этап на контроль.",
                @"SELECT s.Id [№],s.OrderId [Заказ],t.StepNo [Шаг],t.Title [Операция],s.Status [Этап],
                  q.Title [Квалификация],t.EquipmentKind [Тип оборудования],e.FullName [Сотрудник],
                  a.Model [Оборудование],p.Status [Статус заказа]
                  FROM dbo.ProductionStage s JOIN dbo.TechOperation t ON t.Id=s.OperationId
                  JOIN dbo.ProductionOrder p ON p.Id=s.OrderId JOIN dbo.Qualification q ON q.Id=t.QualificationId
                  LEFT JOIN dbo.Employee e ON e.Id=s.EmployeeId LEFT JOIN dbo.Equipment a ON a.Id=s.EquipmentId
                  ORDER BY s.OrderId DESC,t.StepNo",
                new Operation("Начать этап",FactoryRole,true,"EXEC dbo.AssignStage @p0,@p1,@p2",
                    Ref("Employee","Сотрудник",Person+" WHERE Status=N'Работает'"),
                    Ref("Machine","Оборудование",Machine+" WHERE Status=N'В работе'")),
                new Operation("На контроль",FactoryRole,true,"EXEC dbo.FinishStage @p0,@p1,@p2",
                    F("Labor","Время сотрудника, ч","money"),F("Machine","Работа оборудования, ч","money")),
                new Operation("Проверить",Quality,true,"EXEC dbo.InspectStage @p0,@p1,@p2",
                    F("Bad","Количество изделий с браком (0 — принять)","int","0"),F("Reason","Причина, если есть брак","optional")));

            yield return new Section(prod,"Потребность","Для каждого запланированного заказа показан дефицит на каждом складе.",
                query: @"SELECT n.OrderId [Заказ],w.Title [Склад],m.Title [Материал],m.Unit [Ед. изм.],n.Qty [Требуется],
                ISNULL(b.Qty,0) [На складе],CASE WHEN n.Qty>ISNULL(b.Qty,0) THEN n.Qty-ISNULL(b.Qty,0) ELSE 0 END [Не хватает]
                FROM dbo.ProductionNeed n JOIN dbo.ProductionOrder p ON p.Id=n.OrderId
                JOIN dbo.Material m ON m.Id=n.MaterialId CROSS JOIN dbo.Warehouse w
                LEFT JOIN dbo.StockBalance b ON b.WarehouseId=w.Id AND b.MaterialId=n.MaterialId
                WHERE p.Status=N'Запланирован' AND w.Kind<>N'Брак' ORDER BY n.OrderId,w.Id,m.Title");
            yield return new Section(prod,"Дефекты","После успешного повторного контроля дефект закрывается автоматически.",
                query: @"SELECT d.Id [№],s.OrderId [Заказ],t.Title [Операция],d.Qty [Кол-во],d.Reason [Причина],
                d.FoundAt [Обнаружен],d.FixedAt [Устранён] FROM dbo.QualityDefect d
                JOIN dbo.ProductionStage s ON s.Id=d.StageId JOIN dbo.TechOperation t ON t.Id=s.OperationId ORDER BY d.Id DESC");

            yield return new Section(supply,"Закупки","Одна закупка соответствует одной позиции. Разрешена частичная приёмка.",
                @"SELECT p.Id [№],s.Title [Поставщик],m.Title [Материал],m.Unit [Ед. изм.],p.Qty [Заказано],
                  ISNULL(a.good,0) [Годные],ISNULL(a.bad,0) [Брак],p.Qty-ISNULL(a.good,0)-ISNULL(a.bad,0) [Осталось],
                  p.UnitPrice [Цена, ₽],CAST(p.Qty*p.UnitPrice AS decimal(18,2)) [Сумма, ₽],
                  p.CreatedOn [Заказан],p.ExpectedOn [Ожидается]
                  FROM dbo.PurchaseOrder p JOIN dbo.SupplierOffer f ON p.OfferId=f.Id
                  JOIN dbo.Supplier s ON s.Id=f.SupplierId JOIN dbo.Material m ON m.Id=f.MaterialId
                  LEFT JOIN (SELECT PurchaseId,CAST(SUM(GoodQty) AS decimal(18,3)) good,CAST(SUM(BadQty) AS decimal(18,3)) bad FROM dbo.PurchaseReceipt
                             GROUP BY PurchaseId) a ON a.PurchaseId=p.Id ORDER BY p.Id DESC",
                new Operation("Новая закупка",Supply,false,"EXEC dbo.PlacePurchase @p0,@p1",
                    Ref("Offer","Поставщик и материал",@"SELECT f.Id,CONCAT(s.Title,N' / ',m.Title,N' · от ',f.MinQty,N' ',m.Unit) Caption
                        FROM dbo.SupplierOffer f JOIN dbo.Supplier s ON s.Id=f.SupplierId JOIN dbo.Material m ON m.Id=f.MaterialId"),
                    F("Qty","Количество","amount")),
                new Operation("Принять поставку",Supply,true,"EXEC dbo.ReceivePurchase @p0,@p1,@p2,@p3,@p4",
                    Ref("Warehouse","Склад годных материалов",Store),
                    Ref("Reject","Склад брака","SELECT Id,Title Caption FROM dbo.Warehouse WHERE Kind=N'Брак'"),
                    F("Good","Принято годных","amount","0"),F("Bad","Брак","amount","0")));

            yield return new Section(supply,"Остатки","Минимум сравнивается с суммой годных запасов по всем складам.",
                query: @"SELECT m.Code [Код],m.Title [Материал],w.Title [Склад],w.Kind [Тип склада],ISNULL(b.Qty,0) [Количество],
                  m.Unit [Ед. изм.],m.MinQty [Минимум], CASE WHEN SUM(CASE WHEN w.Kind<>N'Брак' THEN ISNULL(b.Qty,0) ELSE 0 END)
                  OVER(PARTITION BY m.Id)<m.MinQty THEN N'Нужна закупка' ELSE N'Достаточно' END [Обеспеченность]
                  FROM dbo.Material m CROSS JOIN dbo.Warehouse w LEFT JOIN dbo.StockBalance b
                  ON b.WarehouseId=w.Id AND b.MaterialId=m.Id ORDER BY m.Code,w.Id");
            yield return new Section(supply,"Приёмки","История поступлений с разделением годных материалов и брака.",
                query: @"SELECT r.Id [№],r.PurchaseId [Закупка],r.ReceivedAt [Дата],m.Title [Материал],
                  r.GoodQty [Годные],w.Title [Склад],r.BadQty [Брак],b.Title [Склад брака] FROM dbo.PurchaseReceipt r
                  JOIN dbo.PurchaseOrder p ON p.Id=r.PurchaseId JOIN dbo.SupplierOffer f ON f.Id=p.OfferId
                  JOIN dbo.Material m ON m.Id=f.MaterialId JOIN dbo.Warehouse w ON w.Id=r.WarehouseId
                  JOIN dbo.Warehouse b ON b.Id=r.RejectWarehouseId ORDER BY r.Id DESC");
            foreach (var section in Catalogs())
                if (section.Table != "Employee" || account.Can(FactoryRole)) yield return section;

            yield return new Section(log,"Трудозатраты","Фактические часы по каждому выполнению, включая доработки.",
                query: @"SELECT l.Id [№],s.OrderId [Заказ],t.Title [Этап],e.FullName [Сотрудник],l.Hours [Часы],l.LoggedAt [Дата]
                 FROM dbo.WorkLog l JOIN dbo.Employee e ON e.Id=l.EmployeeId JOIN dbo.ProductionStage s ON s.Id=l.StageId
                 JOIN dbo.TechOperation t ON t.Id=s.OperationId ORDER BY l.Id DESC");
            yield return new Section(log,"Работа оборудования","Фактическое время работы по этапам заказа.",
                query: @"SELECT l.Id [№],s.OrderId [Заказ],t.Title [Этап],e.InventoryNo [Инв. №],e.Model [Оборудование],
                 l.Hours [Часы],l.LoggedAt [Дата] FROM dbo.EquipmentUsageLog l JOIN dbo.Equipment e ON e.Id=l.EquipmentId
                 JOIN dbo.ProductionStage s ON s.Id=l.StageId JOIN dbo.TechOperation t ON t.Id=s.OperationId ORDER BY l.Id DESC");
            if (account.Can(Admin))
                yield return new Section("Доступ","Пользователи","Выберите пользователя и нажмите «Сотрудник», чтобы изменить привязку.",
                    @"SELECT u.Id [№],u.Login [Логин],
                       COALESCE(e.StaffCode + N' · ' + e.FullName, N'Без привязки') [Сотрудник],
                       r.Title [Роль],CASE WHEN u.Enabled=1 THEN N'Активен' ELSE N'Отключён' END [Доступ]
                     FROM dbo.[User] u JOIN dbo.UserRole ur ON ur.UserId=u.Id JOIN dbo.[Role] r ON r.Id=ur.RoleId
                     LEFT JOIN dbo.Employee e ON e.Id=u.EmployeeId ORDER BY u.Id,r.Title",
                    new Operation("Создать",Admin,false,"CreateUser",F("Login","Логин"),F("Password","Пароль от 8 символов","password"),Ref("Role","Роль",Roles),UserEmployee()),
                    new Operation("Сотрудник",Admin,true,"SetEmployee",UserEmployee()),
                    new Operation("Добавить роль",Admin,true,"INSERT dbo.UserRole(UserId,RoleId) VALUES(@p0,@p1)",Ref("Role","Новая роль",Roles)),
                    new Operation("Вкл. / откл.",Admin,true,"ToggleUser"));
        }
    }
}
