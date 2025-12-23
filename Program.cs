using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DevartOracleRepro;

public class Program
{
  public static async Task<int> Main(string[] args)
  {
    var connStr = Environment.GetEnvironmentVariable("DEVART_ORACLE_CONN");
    connStr = connStr ?? "ConnStringValue";
    if (string.IsNullOrWhiteSpace(connStr))
    {
      Console.WriteLine("Please set DEVART_ORACLE_CONN environment variable to an Oracle connection string.");
      Console.WriteLine("Example: User Id=myuser;Password=mypw;Data Source=//host:1521/ORCLPDB1");
      return 2;
    }

    if (args.Length > 0 && args[0] == "ensure-db")
    {
      try
      {
        await using var ctx = new TestDbContext(connStr);
        Console.WriteLine("Ensuring database is created (EnsureCreated)...");
        var created = await ctx.Database.EnsureCreatedAsync();
        Console.WriteLine(created ? "Database/schema created." : "Database/schema already existed.");

        Console.WriteLine("Seeding a sample TestEntity and Subscription...");
        var entity = new TestEntity
        {
          Id = Guid.NewGuid().ToString(),
          Content = "{\"seed\":true}",
          CreationTime = DateTimeOffset.UtcNow,
          Reference = "seed-mut",
          Revision = 1
        };

        var sub = new TestSubscriptionEntity
        {
          Id = Guid.NewGuid().ToString(),
          LastChange = DateTimeOffset.UtcNow,
          SomeProperty = "000001",
          TestEntity = entity
        };

        ctx.Subscriptions.Add(sub);
        await ctx.SaveChangesAsync();
        Console.WriteLine("Seeded sample data.");


        return 0;
      }
      catch (Exception ex)
      {
        Console.WriteLine("Exception while ensuring DB:");
        Console.WriteLine(ex.ToString());
        return 5;
      }
    }

    if (args.Length > 0 && args[0] == "fuzz")
    {
      Console.WriteLine("[fuzz] Running automated variations to trigger bad SQL generation...");
      var iterations = args.Contains("--count") ? int.Parse(args[Array.IndexOf(args, "--count") + 1]) : 50;
      try
      {
        // Concurrent mode (original behavior)
        var concurrency = args.Contains("--concurrency") ? int.Parse(args[Array.IndexOf(args, "--concurrency") + 1]) : 5;
        Console.WriteLine($"[fuzz] Running with concurrency={concurrency}");

        var tasks = new List<Task>();
        for (int i = 0; i < concurrency; i++)
        {
          int workerId = i;
          tasks.Add(Task.Run(async () =>
          {
            for (int j = 0; j < iterations / concurrency; j++)
            {
              var iterationId = $"worker{workerId}-iter{j}";
              Console.WriteLine($"\n========== [{iterationId}] START ==========");

              await using var ctx = new TestDbContext(connStr);
              var sub = await ctx.Subscriptions.Include(s => s.TestEntity).FirstOrDefaultAsync(s => s.SomeProperty == "000001");
              if (sub == null)
              {
                Console.WriteLine($"[{iterationId}] Skipping - seed not found");
                continue;
              }

              var entity = sub.TestEntity;
              if (entity == null)
              {
                Console.WriteLine($"[{iterationId}] Skipping - entity not found");
                continue;
              }

              entity.Content = "{\"someproperty\":\"somevalue\"}";
              entity.Revision += 1;
              entity.Reference = $"fuzz-{workerId}-{j}";

              sub.LastChange = DateTimeOffset.UtcNow;

              ctx.TestEntities.Update(entity);
              ctx.Subscriptions.Update(sub);

              try
              {
                await ctx.SaveChangesAsync();
                Console.WriteLine($"[{iterationId}] SUCCESS");
              }
              catch (Exception ex)
              {
                Console.WriteLine($"\n!!!!!!!!!! [{iterationId}] FAILED - THIS IS THE TRIGGER !!!!!!!!!!!");
                Console.WriteLine($"Worker: {workerId}, Iteration: {j}");
                Console.WriteLine($"Exception:");
                Console.WriteLine(ex.ToString());
                Console.WriteLine($"!!!!!!!!!! END FAILURE REPORT !!!!!!!!!!!!!");
                throw; // Stop on first failure
              }
            }
          }));
        }

        await Task.WhenAll(tasks);


        Console.WriteLine("[fuzz] All iterations completed successfully (bug not triggered)");
        return 0;
      }
      catch (Exception ex)
      {
        Console.WriteLine("\n[fuzz] Exception during fuzzing (bug triggered):");
        Console.WriteLine(ex.ToString());
        return 11;
      }
    }

    // Default: no args provided
    Console.WriteLine("Usage:");
    Console.WriteLine("  ensure-db [--seed]  - Create schema and optionally seed");
    Console.WriteLine("  raw-exec            - Execute malformed SQL directly to prove ORA-00933");
    Console.WriteLine("  fuzz [--count N] [--concurrency M] - Stress test with variations");
    Console.WriteLine("  update-seed         - Update the seeded entities");
    return 0;
  }
}

public class CommandLoggingInterceptor : DbCommandInterceptor
{
  private static string ParamsToString(DbCommand command)
  {
    var parts = new List<string>();
    foreach (DbParameter p in command.Parameters)
    {
      parts.Add($"{p.ParameterName}={p.Value}({p.DbType})");
    }
    return string.Join(", ", parts);
  }

  public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
  {
    Console.WriteLine("[Interceptor] Executing command:");
    Console.WriteLine(command.CommandText);
    Console.WriteLine("[Interceptor] Params: " + ParamsToString(command));
    return base.ReaderExecuting(command, eventData, result);
  }

  public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
  {
    Console.WriteLine("[Interceptor] Executing command (async):");
    Console.WriteLine(command.CommandText);
    Console.WriteLine("[Interceptor] Params: " + ParamsToString(command));
    return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
  }

  public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
  {
    Console.WriteLine("[Interceptor] Executing non-query:");
    Console.WriteLine(command.CommandText);
    Console.WriteLine("[Interceptor] Params: " + ParamsToString(command));
    return base.NonQueryExecuting(command, eventData, result);
  }

  public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
  {
    Console.WriteLine("[Interceptor] Executing non-query (async):");
    Console.WriteLine(command.CommandText);
    Console.WriteLine("[Interceptor] Params: " + ParamsToString(command));
    return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
  }

  public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
  {
    Console.WriteLine("[Interceptor] Executing scalar:");
    Console.WriteLine(command.CommandText);
    Console.WriteLine("[Interceptor] Params: " + ParamsToString(command));
    return base.ScalarExecuting(command, eventData, result);
  }

  public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
  {
    Console.WriteLine("[Interceptor] Executing scalar (async):");
    Console.WriteLine(command.CommandText);
    Console.WriteLine("[Interceptor] Params: " + ParamsToString(command));
    return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
  }
}

