using System;
using System.Configuration;
using System.Data.Entity;
using System.Data.Entity.SqlServer;
using Microsoft.Data.SqlClient;

namespace Factory
{
    [DbConfigurationType(typeof(MicrosoftSqlDbConfiguration))]
    internal sealed class Db : DbContext
    {
        internal static string ConnectionString
        {
            get
            {
                string value = Environment.GetEnvironmentVariable("FACTORY_CONNECTION_STRING");
                if (string.IsNullOrWhiteSpace(value))
                    value = ConfigurationManager.ConnectionStrings["Factory"]?.ConnectionString;
                if (string.IsNullOrWhiteSpace(value))
                    throw new ConfigurationErrorsException("Укажите строку подключения Factory в App.config.");

                var settings = new SqlConnectionStringBuilder(value);
                if (string.IsNullOrWhiteSpace(settings.InitialCatalog) ||
                    Array.Exists(new[] { "master", "tempdb", "model", "msdb", "RemontMarketVariant3" },
                        name => string.Equals(name, settings.InitialCatalog, StringComparison.OrdinalIgnoreCase)))
                    throw new ConfigurationErrorsException("Укажите отдельную базу предприятия в строке подключения Factory.");
                return settings.ConnectionString;
            }
        }

        static Db()
        {
            System.Data.Entity.Database.SetInitializer<Db>(null);
        }

        internal Db() : base(new SqlConnection(ConnectionString), true)
        {
            Database.CommandTimeout = 8;
        }

        public DbSet<UserRow> Users { get; set; }
        public DbSet<EmployeeRow> Employees { get; set; }
        public DbSet<RoleRow> Roles { get; set; }
        public DbSet<UserRoleRow> UserRoles { get; set; }

        protected override void OnModelCreating(DbModelBuilder model)
        {
            model.HasDefaultSchema("dbo");
            model.Entity<UserRow>().ToTable("User").HasKey(x => x.Id);
            model.Entity<UserRow>().Property(x => x.Login).IsRequired().HasMaxLength(60);
            model.Entity<UserRow>().Property(x => x.Salt).IsRequired().IsFixedLength().HasMaxLength(16);
            model.Entity<UserRow>().Property(x => x.PasswordHash).IsRequired().IsFixedLength().HasMaxLength(32);
            model.Entity<EmployeeRow>().ToTable("Employee").HasKey(x => x.Id);
            model.Entity<EmployeeRow>().Property(x => x.StaffCode).IsRequired().HasMaxLength(32);
            model.Entity<EmployeeRow>().Property(x => x.FullName).IsRequired().HasMaxLength(140);
            model.Entity<UserRow>().HasOptional(x => x.Employee).WithMany()
                .HasForeignKey(x => x.EmployeeId).WillCascadeOnDelete(false);
            model.Entity<RoleRow>().ToTable("Role").HasKey(x => x.Id);
            model.Entity<RoleRow>().Property(x => x.Title).IsRequired().HasMaxLength(40);
            model.Entity<UserRoleRow>().ToTable("UserRole").HasKey(x => new { x.UserId, x.RoleId });
        }
    }

    internal sealed class UserRow
    {
        public int Id { get; set; }
        public string Login { get; set; }
        public byte[] Salt { get; set; }
        public byte[] PasswordHash { get; set; }
        public bool Enabled { get; set; }
        public int? EmployeeId { get; set; }
        public EmployeeRow Employee { get; set; }
    }

    internal sealed class EmployeeRow
    {
        public int Id { get; set; }
        public string StaffCode { get; set; }
        public string FullName { get; set; }
    }

    internal sealed class RoleRow
    {
        public int Id { get; set; }
        public string Title { get; set; }
    }

    internal sealed class UserRoleRow
    {
        public int UserId { get; set; }
        public int RoleId { get; set; }
    }
}
