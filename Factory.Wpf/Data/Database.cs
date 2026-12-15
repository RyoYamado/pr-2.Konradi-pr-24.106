using System;
using System.Data.Entity;
using System.Data;
using Microsoft.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Factory
{
    internal sealed class Database : IDisposable
    {
        internal Db Context { get; } = new Db();
        private readonly DbContextTransaction transaction;

        internal Database()
        {
            try
            {
                transaction = Context.Database.BeginTransaction();
                Run("SET ARITHABORT ON; SET XACT_ABORT ON;");
            }
            catch
            {
                Context.Dispose();
                throw;
            }
        }

        internal DataTable Query(string sql, params object[] args)
        {
            using (var command = Command(sql, args))
            using (var adapter = new SqlDataAdapter(command))
            {
                var table = new DataTable();
                adapter.Fill(table);
                return table;
            }
        }

        internal object Scalar(string sql, params object[] args)
        {
            using (var command = Command(sql, args)) return command.ExecuteScalar();
        }

        internal int Run(string sql, params object[] args)
        {
            using (var command = Command(sql, args)) return command.ExecuteNonQuery();
        }

        private SqlCommand Command(string sql, object[] args)
        {
            var cmd = new SqlCommand(sql, (SqlConnection)Context.Database.Connection,
                (SqlTransaction)transaction.UnderlyingTransaction);
            cmd.CommandTimeout = Context.Database.CommandTimeout ?? 8;
            for (int i = 0; i < args.Length; i++)
                cmd.Parameters.AddWithValue("@p" + i, args[i] ?? DBNull.Value);
            return cmd;
        }

        internal void Commit() => transaction.Commit();
        public void Dispose()
        {
            transaction.Dispose();
            Context.Dispose();
        }

        private static Database OpenDatabase()
        {
            try
            {
                return new Database();
            }
            catch (Exception ex) when (ex.GetBaseException() is SqlException sql && sql.Number == 4060)
            {
                var cs = new SqlConnectionStringBuilder(Db.ConnectionString);
                string name = cs.InitialCatalog;
                cs.InitialCatalog = "master";
                using (var master = new SqlConnection(cs.ConnectionString))
                using (var cmd = new SqlCommand(
                    "IF DB_ID(@db) IS NULL BEGIN DECLARE @sql nvarchar(300)=N'CREATE DATABASE '+QUOTENAME(@db); EXEC(@sql); END", master))
                {
                    master.Open();
                    cmd.Parameters.AddWithValue("@db", name);
                    cmd.ExecuteNonQuery();
                }
                using (var previous = new SqlConnection(Db.ConnectionString)) SqlConnection.ClearPool(previous);
                return new Database();
            }
        }

        internal static bool Initialize()
        {
            using (var db = OpenDatabase())
            {
                if (db.Scalar("SELECT OBJECT_ID('dbo.InspectStage','P')") == DBNull.Value)
                    InitializeSchema(db);

                if (db.Scalar("SELECT COL_LENGTH('dbo.User','EmployeeId')") == DBNull.Value)
                    throw new InvalidOperationException("Обновите базу скриптом FactoryStudy.sql и повторите подключение.");

                bool first = !db.Context.Users.Any();
                db.Commit();
                return first;
            }
        }

        private static void InitializeSchema(Database db)
        {
            db.Context.Database.CommandTimeout = 30;
            db.Run(@"DECLARE @rc int;
                EXEC @rc=sys.sp_getapplock @Resource=N'FactorySetup',@LockMode='Exclusive',@LockTimeout=15000;
                IF @rc<0 THROW 51020,N'Другой клиент выполняет настройку. Повторите вход.',1;");
            if (db.Scalar("SELECT OBJECT_ID('dbo.InspectStage','P')") != DBNull.Value) return;
            if ((int)db.Scalar("SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0") != 0)
                throw new InvalidOperationException("В базе уже есть другая схема. Проверьте подключение Factory.");

            var assembly = Assembly.GetExecutingAssembly();
            var files = assembly.GetManifestResourceNames().Where(x => x.EndsWith(".sql")).OrderBy(x => x).ToList();
            if (files.Count != 3) throw new InvalidOperationException("Создайте таблицы скриптом FactoryStudy.sql и повторите подключение.");
            foreach (string file in files)
            using (var reader = new StreamReader(assembly.GetManifestResourceStream(file), Encoding.UTF8))
            {
                foreach (string batch in Regex.Split(reader.ReadToEnd(), @"(?im)^[ \t]*GO[ \t]*\r?$"))
                    if (!string.IsNullOrWhiteSpace(batch)) db.Run(batch);
            }
        }

        internal static string Explain(Exception error)
        {
            var sql = error as SqlException ?? error.GetBaseException() as SqlException;
            if (sql == null) return error.Message;
            switch (sql.Number)
            {
                case 2601: case 2627: return "Такая запись уже существует или ресурс занят.";
                case 547: return "Проверьте допустимые значения и связи. Записи, которые уже используются, удалить нельзя.";
                case 2628: case 8152: return "Слишком длинное значение. Сократите текст.";
                case 8115: return "Число выходит за допустимые пределы.";
                case -2: case 2: case 26: case 53: case 4060: case 18456:
                    return "Нет подключения к базе. Проверьте экземпляр SQL Server, имя базы и права доступа.";
                case 1205: return "Данные одновременно менял другой пользователь. Обновите список и повторите действие.";
                default: return sql.Message;
            }
        }
    }
}
