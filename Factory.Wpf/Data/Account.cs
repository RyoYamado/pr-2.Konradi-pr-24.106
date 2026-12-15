using System;
using System.Data.Entity;
using System.Linq;
using System.Security.Cryptography;

namespace Factory
{
    internal sealed class Account
    {
        internal const string Admin = "Администратор", Supply = "Снабжение",
            FactoryRole = "Производство", Quality = "Контроль качества";
        internal int Id { get; private set; }
        internal string Login { get; private set; }
        internal string EmployeeName { get; private set; }
        internal string[] Roles { get; private set; }

        internal bool Can(string role) => role == null || Roles.Contains(Admin) || Roles.Contains(role);

        internal void Authorize(Database db, string role)
        {
            var rights = (from link in db.Context.UserRoles
                     join user in db.Context.Users on link.UserId equals user.Id
                     join roleRow in db.Context.Roles on link.RoleId equals roleRow.Id
                     where user.Id == Id && user.Enabled
                     orderby roleRow.Title
                     select new { Role = roleRow.Title, Name = user.Employee.FullName }).ToArray();
            Roles = rights.Select(x => x.Role).ToArray();
            EmployeeName = rights.FirstOrDefault()?.Name;
            if (Roles.Length == 0 || !Can(role)) throw new InvalidOperationException("Нет прав. Проверьте учётную запись.");
        }

        private static byte[] Hash(string password, byte[] salt)
        {
            using (var pb = new Rfc2898DeriveBytes(password, salt, 210000, HashAlgorithmName.SHA256))
                return pb.GetBytes(32);
        }

        internal static Account Enter(string login, string password, bool first)
        {
            using (var db = new Database())
            {
                if (first)
                {
                    if ((int)db.Scalar("SELECT COUNT(*) FROM dbo.[User] WITH(UPDLOCK,HOLDLOCK)") != 0)
                        throw new InvalidOperationException("Администратор уже создан. Откройте приложение заново.");
                    int role = db.Context.Roles.Single(r => r.Title == Admin).Id;
                    Create(db, login, password, role);
                }
                var user = db.Context.Users.AsNoTracking().SingleOrDefault(x => x.Enabled && x.Login == login);
                const string wrong = "Неверное имя пользователя или пароль.";
                if (user == null) throw new InvalidOperationException(wrong);
                var actual = Hash(password, user.Salt);
                var expected = user.PasswordHash;
                int mismatch = 0;
                for (int i = 0; i < actual.Length; i++) mismatch |= actual[i] ^ expected[i];
                if (mismatch != 0) throw new InvalidOperationException(wrong);
                var account = new Account { Id = user.Id, Login = user.Login };
                account.Authorize(db, null);
                db.Commit();
                return account;
            }
        }

        internal static void Create(Database db, string login, string password, int role, int? employeeId = null)
        {
            if (string.IsNullOrWhiteSpace(login) || login.Length > 60 || password.Length < 8 || string.IsNullOrWhiteSpace(password))
                throw new InvalidOperationException("Укажите логин до 60 символов и пароль от 8 символов.");
            var salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            var user = new UserRow { Login = login, Salt = salt, PasswordHash = Hash(password, salt), Enabled = true, EmployeeId = employeeId };
            db.Context.Users.Add(user);
            db.Context.SaveChanges();
            db.Context.UserRoles.Add(new UserRoleRow { UserId = user.Id, RoleId = role });
            db.Context.SaveChanges();
        }
    }
}
