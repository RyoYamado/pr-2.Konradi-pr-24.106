using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using static Factory.Account;

namespace Factory
{
    internal sealed class Field
    {
        internal string Key, Caption, Kind, Source, Initial;
        internal bool Fixed;
        internal Field(string key, string caption, string kind = "text", string source = null,
                       string initial = null, bool fixedOnEdit = false)
        {
            Key = key; Caption = caption; Kind = kind; Source = source; Initial = initial; Fixed = fixedOnEdit;
        }
    }

    internal sealed class Operation
    {
        internal string Title, Role, Sql;
        internal Field[] Fields;
        internal bool Selected;
        internal Operation(string title, string role, bool selected, string sql, params Field[] fields)
        {
            Title = title; Role = role; Selected = selected; Sql = sql; Fields = fields;
        }
    }

    internal sealed class Section
    {
        internal string Group, Title, Description, ListSql, Table, EditRole;
        internal Field[] Fields;
        internal Operation[] Actions = new Operation[0];

        internal Section(string group, string title, string description, string query, params Operation[] actions)
        {
            Group = group; Title = title; Description = description; ListSql = query; Actions = actions;
        }

        // Имена таблиц и полей задаются только в коде. Ввод передаётся параметрами.
        internal Section(string group, string title, string table, string role, params Field[] fields)
        {
            Group = group; Title = title; Table = table; EditRole = role; Fields = fields;
            Description = "Выберите строку для просмотра или изменения записи.";
            string joins = "";
            var columns = new List<string> { "a.Id AS [№]" };
            foreach (var field in fields)
            {
                string column = "a.[" + field.Key + "]";
                if (field.Kind == "ref")
                {
                    string alias = "v" + columns.Count;
                    joins += " LEFT JOIN (" + field.Source + ") " + alias + " ON " + alias + ".Id=" + column;
                    column = alias + ".Caption";
                }
                columns.Add(column + " AS [" + field.Caption + "]");
            }
            ListSql = "SELECT " + string.Join(",", columns) + " FROM dbo.[" + table + "] a" + joins + " ORDER BY a.Id";
        }

        internal void Save(Account account, int? id, object[] values)
        {
            using (var db = new Database())
            {
                account.Authorize(db, EditRole);
                string table = "dbo.[" + Table + "]";
                var names = Fields.Select(f => "[" + f.Key + "]").ToArray();
                var args = Fields.Select((f, index) => "@p" + index).ToArray();
                if (id == null)
                    db.Run("INSERT " + table + "(" + string.Join(",", names) + ") VALUES(" + string.Join(",", args) + ")", values);
                else
                {
                    if (Table == "TechOperation" && (int)db.Scalar(
                        "SELECT COUNT(*) FROM dbo.ProductionStage WHERE OperationId=@p0", id.Value) > 0)
                        throw new InvalidOperationException("Операция уже используется. Создайте новый маршрут.");
                    var sets = names.Select((n, i) => n + "=" + args[i]).Where((n, i) => !Fields[i].Fixed).ToList();
                    if (sets.Count == 0) throw new InvalidOperationException("Удалите связь и добавьте новую.");
                    int changed = db.Run("UPDATE " + table + " SET " + string.Join(",", sets) + " WHERE Id=@p" + names.Length,
                        values.Concat(new object[] { id.Value }).ToArray());
                    if (changed != 1) throw new InvalidOperationException("Запись удалена. Обновите список.");
                }
                db.Commit();
            }
        }

        internal void Delete(Account account, int id)
        {
            using (var db = new Database())
            {
                account.Authorize(db, EditRole);
                if (Table == "Employee" && (int)db.Scalar(
                    "SELECT COUNT(*) FROM dbo.[User] WHERE EmployeeId=@p0", id) > 0)
                    throw new InvalidOperationException("Сначала снимите привязку сотрудника в разделе «Пользователи».");
                db.Run("DELETE FROM dbo.[" + Table + "] WHERE Id=@p0", id);
                db.Commit();
            }
        }

        internal static void Execute(Account account, Operation op, int id, object[] fields)
        {
            using (var db = new Database())
            {
                account.Authorize(db, op.Role);
                object[] values = op.Selected ? new object[] { id }.Concat(fields).ToArray() : fields;
                if (op.Sql == "CreateUser")
                    Create(db, (string)fields[0], (string)fields[1], (int)fields[2], (int?)fields[3]);
                else if (op.Sql == "SetEmployee")
                {
                    var target = db.Context.Users.SingleOrDefault(x => x.Id == id);
                    if (target == null) throw new InvalidOperationException("Пользователь не найден. Обновите список.");
                    target.EmployeeId = (int?)fields[0];
                    db.Context.SaveChanges();
                }
                else
                {
                    if (op.Sql == "ToggleUser")
                    {
                        if (id == account.Id) throw new InvalidOperationException("Свою учётную запись отключить нельзя.");
                        db.Run("UPDATE dbo.[User] SET Enabled=1-Enabled WHERE Id=@p0", id);
                    }
                    else db.Run(op.Sql, values);
                }
                db.Commit();
            }
        }
    }

    internal static partial class Sections
    {
        private static Field F(string key, string caption, string type = "text", string initial = null)
            => new Field(key, caption, type, initial: initial);
        private static Field Pick(string key, string caption, string options, bool locked = false)
            => new Field(key, caption, "choice", options, fixedOnEdit: locked);
        private static Field Ref(string key, string caption, string query, bool locked = true)
            => new Field(key, caption, "ref", query, fixedOnEdit: locked);

        private const string Product = "SELECT Id, Sku+N' · '+Title Caption FROM dbo.Product";
        private const string Material = "SELECT Id, Code+N' · '+Title+N' ('+Unit+N')' Caption FROM dbo.Material";
        private const string Person = "SELECT Id,StaffCode+N' · '+FullName Caption FROM dbo.Employee";
        private static Field UserEmployee()
            => new Field("EmployeeId", "Сотрудник (необязательно)", "optionalRef", Person);
        private const string Machine = "SELECT Id,InventoryNo+N' · '+Model+N' / '+Kind Caption FROM dbo.Equipment";
        private const string Skill = "SELECT Id,Title Caption FROM dbo.Qualification";
        private const string Route = @"SELECT r.Id,p.Sku+N' · '+p.Title+N' / '+r.Title Caption
            FROM dbo.TechRoute r JOIN dbo.Product p ON p.Id=r.ProductId";
        private const string Store = "SELECT Id,Title Caption FROM dbo.Warehouse WHERE Kind<>N'Брак'";
        private const string Roles = "SELECT Id,Title Caption FROM dbo.[Role]";

        private static IEnumerable<Section> Catalogs()
        {
            const string g = "Справочники", tech = "Технология", staff = "Ресурсы";
            yield return new Section(g,"Продукция","Product",FactoryRole,
                F("Sku","Артикул"), F("Title","Наименование"), F("Category","Категория"),
                F("Description","Описание"), F("Unit","Ед. изм."), Pick("Status","Статус","Активен|Снят с производства"));
            yield return new Section(g,"Материалы","Material",Supply,
                F("Code","Код"), F("Title","Наименование"), Pick("Kind","Тип","Сырьё|Комплектующее"),
                F("Unit","Ед. изм."), F("MinQty","Мин. остаток","amount"), F("Price","Цена, ₽","money"));
            yield return new Section(g,"Поставщики","Supplier",Supply,
                F("Inn","ИНН","inn"), F("Title","Наименование"), F("Contacts","Контакты"),
                F("Rating","Рейтинг 1–5","int"), F("Terms","Условия оплаты"));
            yield return new Section(g,"Условия поставок","SupplierOffer",Supply,
                Ref("SupplierId","Поставщик","SELECT Id,Title+N' · '+Inn Caption FROM dbo.Supplier"),
                Ref("MaterialId","Материал",Material), F("LeadDays","Срок, дней","int"),
                F("MinQty","Мин. партия","amount"), F("Price","Цена, ₽","money"), F("Discount","Скидка, %","money","0"));
            yield return new Section(g,"Склады","Warehouse",Supply,
                F("Title","Наименование"), Pick("Kind","Тип","Основной|Временный|Брак",true));
            yield return new Section(tech,"Состав изделия","BillOfMaterials",FactoryRole,
                Ref("ProductId","Продукция",Product), Ref("MaterialId","Материал",Material),
                F("Qty","Расход на единицу","amount"));
            yield return new Section(tech,"Маршруты","TechRoute",FactoryRole,
                Ref("ProductId","Продукция",Product), F("Title","Маршрут"));
            yield return new Section(tech,"Операции","TechOperation",FactoryRole,
                Ref("RouteId","Маршрут",Route), F("StepNo","Шаг","int"), F("Title","Операция"),
                Ref("QualificationId","Квалификация",Skill,false), F("EquipmentKind","Тип оборудования"));
            yield return new Section(staff,"Сотрудники","Employee",Admin,
                F("StaffCode","Табельный №"), F("FullName","ФИО"), F("Position","Должность"), F("Department","Отдел"),
                Pick("PayType","Оплата","Почасовая|Оклад"), F("Rate","Ставка, ₽","money"), Pick("Status","Статус","Работает|Уволен"));
            yield return new Section(staff,"Квалификации","Qualification",FactoryRole,F("Title","Квалификация"));
            yield return new Section(staff,"Допуски сотрудников","EmployeeQualification",FactoryRole,
                Ref("EmployeeId","Сотрудник",Person), Ref("QualificationId","Квалификация",Skill));
            yield return new Section(staff,"Оборудование","Equipment",FactoryRole,
                F("InventoryNo","Инв. №"), F("Model","Модель"), F("Kind","Тип"), F("Specs","Характеристики"),
                F("InService","Дата ввода","date"), Pick("Status","Статус","В работе|В ремонте|На ТО|Списано"));
            yield return new Section(staff,"График ТО","Maintenance",FactoryRole,
                Ref("EquipmentId","Оборудование",Machine), F("FromDate","Начало","date"),
                F("ToDate","Окончание","date"), F("Details","Работы"));
        }
    }
}
