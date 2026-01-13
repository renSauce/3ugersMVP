using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemLogin.Domain;

namespace SystemLogin;

public class AccountService(AppDbContext db, PasswordHasher hasher)
{
    public async Task NewAccountAsync(string username, string password, bool isAdmin = false)
    {
        var (salt, saltedPasswordHash) = hasher.Hash(password);
        db.Accounts.Add(new Account
        {
            Username = username,
            Salt = salt,
            SaltedPasswordHash = saltedPasswordHash,
            IsAdmin = isAdmin
        });
        await db.SaveChangesAsync();
    }

    public Task<bool> UsernameExistsAsync(string username)
    {
        return db.Accounts.AnyAsync(a => a.Username == username);
    }

    public async Task<bool> CredentialsCorrectAsync(string username, string password)
    {
        var account = await db.Accounts.FirstAsync(a => a.Username == username);
        return hasher.PasswordCorrect(password, account.Salt, account.SaltedPasswordHash);
    }

    public Task<bool> UserIsAdminAsync(string username)
    {
        return db.Accounts.Where(a => a.Username == username).Select(a => a.IsAdmin).FirstAsync();
    }

    public Task<Account> GetAccountAsync(string username)
    {
        return db.Accounts.FirstAsync(a => a.Username == username);
    }
}

public class CustomerService(AppDbContext db)
{
    public async Task<List<Customer>> GetCustomersAsync()
    {
        return await db.Customers.OrderBy(c => c.Name).ToListAsync();
    }

    public async Task CreateCustomerAsync(int accountId, string name, string address)
    {
        db.Customers.Add(new Customer
        {
            AccountId = accountId,
            Name = name,
            Address = address
        });
        await db.SaveChangesAsync();
    }
}

public class OrderService(AppDbContext db)
{
    public Task<List<Order>> GetOrdersAsync()
    {
        return db.Orders
            .Include(o => o.Customer)
            .Include(o => o.Lines)
                .ThenInclude(l => l.Product)
            .OrderBy(o => o.Id)
            .ToListAsync();
    }

    public async Task<int> CreateOrderAsync(int customerId, IReadOnlyDictionary<BlockColor, int> quantities)
    {
        var productsByColor = await db.Products.ToDictionaryAsync(p => p.Color);

        var order = new Order
        {
            CustomerId = customerId,
            Status = OrderStatus.Pending
        };

        foreach (var entry in quantities)
        {
            if (entry.Value <= 0)
                continue;

            if (!productsByColor.TryGetValue(entry.Key, out var product))
                throw new InvalidOperationException($"Product for color '{entry.Key}' is not configured.");

            order.Lines.Add(new OrderLine
            {
                ProductId = product.Id,
                Quantity = entry.Value
            });
        }

        if (order.Lines.Count == 0)
            throw new InvalidOperationException("Order must contain at least one block.");

        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    }

    public async Task UpdateStatusAsync(int orderId, OrderStatus status)
    {
        var order = await db.Orders.FirstAsync(o => o.Id == orderId);
        order.Status = status;
        await db.SaveChangesAsync();
    }

    public Task<Order> GetOrderDetailsAsync(int orderId)
    {
        return db.Orders
            .Include(o => o.Customer)
            .Include(o => o.Lines)
                .ThenInclude(l => l.Product)
            .FirstAsync(o => o.Id == orderId);
    }
}

public class PasswordHasher(
    int saltLength = 128 / 8,
    int hashIterations = 600_000
    // salt and iterations according to https://en.wikipedia.org/wiki/PBKDF2
)
{
    public bool PasswordCorrect(string password, byte[] salt, byte[] saltedPasswordHash)
    {
        return CryptographicOperations.FixedTimeEquals(Hash(salt, password), saltedPasswordHash);
    }

    private byte[] Hash(byte[] salt, string password)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            hashIterations,
            HashAlgorithmName.SHA256,
            256 / 8 // Due to SHA256
        );
    }

    public (byte[] Salt, byte[] Hash) Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(saltLength);
        return (salt, Hash(salt, password));
    }
}

public class AppDbContext(string dbPath = "../../../database.sqlite") : DbContext
{
    public DbSet<Account> Accounts { get; set; }
    public DbSet<Customer> Customers { get; set; }
    public DbSet<Product> Products { get; set; }
    public DbSet<Order> Orders { get; set; }
    public DbSet<OrderLine> OrderLines { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite($"Data Source={dbPath}");
    }

    public async Task EnsureSchemaAsync()
    {
        await Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS users (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                username TEXT NOT NULL UNIQUE,
                saltedPasswordHash BLOB NOT NULL,
                salt BLOB NOT NULL,
                isAdmin INTEGER NOT NULL
            );
            """);
        await Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS idx_users_username
            ON users(username);
            """);
        await Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS customers (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                user_id INTEGER NOT NULL,
                name TEXT NOT NULL,
                address TEXT NOT NULL,
                FOREIGN KEY (user_id) REFERENCES users(id)
            );
            """);
        await Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS products (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                color INTEGER NOT NULL,
                outline TEXT NOT NULL,
                order_bin TEXT NOT NULL,
                resort_bin TEXT NOT NULL
            );
            """);
        await Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS orders (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                customer_id INTEGER NOT NULL,
                status INTEGER NOT NULL,
                FOREIGN KEY (customer_id) REFERENCES customers(id)
            );
            """);
        await Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS order_lines (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                order_id INTEGER NOT NULL,
                product_id INTEGER NOT NULL,
                quantity INTEGER NOT NULL,
                FOREIGN KEY (order_id) REFERENCES orders(id),
                FOREIGN KEY (product_id) REFERENCES products(id)
            );
            """);

        await EnsureCustomerUserIdColumnAsync();
    }

    private async Task EnsureCustomerUserIdColumnAsync()
    {
        if (!await ColumnExistsAsync("customers", "user_id"))
        {
            await Database.ExecuteSqlRawAsync("""
                ALTER TABLE customers
                ADD COLUMN user_id INTEGER NOT NULL DEFAULT 0;
                """);
        }

        if (await ColumnExistsAsync("customers", "account_id"))
        {
            await Database.ExecuteSqlRawAsync("""
                UPDATE customers
                SET user_id = account_id
                WHERE user_id = 0;
                """);
        }
    }

    private async Task<bool> ColumnExistsAsync(string tableName, string columnName)
    {
        await using var connection = Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT 1 FROM pragma_table_info('{tableName}') WHERE name = $column LIMIT 1;";
        var columnParam = command.CreateParameter();
        columnParam.ParameterName = "$column";
        columnParam.Value = columnName;
        command.Parameters.Add(columnParam);

        var result = await command.ExecuteScalarAsync();
        return result != null;
    }
}

[Table("customers")]
public class Customer
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Required]
    [MaxLength(20)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(30)]
    [Column("address")]
    public string Address { get; set; } = string.Empty;

    [Column("user_id")]
    public int AccountId { get; set; }

    public Account Account { get; set; } = null!;

    public ICollection<Order> Orders { get; set; } = new List<Order>();
}

[Table("users")]
public class Account
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Required]
    [MaxLength(32)]
    [Column("username")]
    public string Username { get; set; } = string.Empty;

    [Required]
    [Column("salt")]
    public byte[] Salt { get; set; } = Array.Empty<byte>();

    [Required]
    [Column("saltedPasswordHash")]
    public byte[] SaltedPasswordHash { get; set; } = Array.Empty<byte>();

    [Column("isAdmin")]
    public bool IsAdmin { get; set; }

    public ICollection<Customer> Customers { get; set; } = new List<Customer>();
}

[Table("products")]
public class Product
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Required]
    [MaxLength(40)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [Column("color")]
    public BlockColor Color { get; set; }

    [Required]
    [MaxLength(60)]
    [Column("outline")]
    public string Outline { get; set; } = string.Empty;

    [Required]
    [MaxLength(40)]
    [Column("order_bin")]
    public string OrderBinId { get; set; } = string.Empty;

    [Required]
    [MaxLength(40)]
    [Column("resort_bin")]
    public string ResortBinId { get; set; } = string.Empty;

    public ICollection<OrderLine> OrderLines { get; set; } = new List<OrderLine>();
}

[Table("orders")]
public class Order
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Column("customer_id")]
    public int CustomerId { get; set; }

    public Customer Customer { get; set; } = null!;

    [Column("status")]
    public OrderStatus Status { get; set; } = OrderStatus.Pending;

    public ICollection<OrderLine> Lines { get; set; } = new List<OrderLine>();
}

[Table("order_lines")]
public class OrderLine
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Column("order_id")]
    public int OrderId { get; set; }

    public Order Order { get; set; } = null!;

    [Column("product_id")]
    public int ProductId { get; set; }

    public Product Product { get; set; } = null!;

    [Column("quantity")]
    public int Quantity { get; set; }
}
