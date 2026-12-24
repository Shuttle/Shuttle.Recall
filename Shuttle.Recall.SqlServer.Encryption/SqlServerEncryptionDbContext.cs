using Microsoft.EntityFrameworkCore;

namespace Shuttle.Recall.SqlServer.Encryption;

public class SqlServerEncryptionDbContext(DbContextOptions<SqlServerEncryptionDbContext> options) : DbContext(options);
