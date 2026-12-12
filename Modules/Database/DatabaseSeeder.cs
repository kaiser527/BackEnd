using System.Text.Json;
using BackEnd.Modules.History.Entities;
using BackEnd.Modules.QuizApp.Entities;
using BackEnd.Modules.QuizContent.Entities;
using BackEnd.Modules.User.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace BackEnd.Modules.Database;

public static class DatabaseSeeder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static string GetSeedFile(string fileName)
    {
        return Path.Combine(AppContext.BaseDirectory, "Modules", "Database", "Seed", fileName);
    }

    private static async Task<List<T>> ReadJsonAsync<T>(
        string fileName)
    {
        var path = GetSeedFile(fileName);

        if (!System.IO.File.Exists(path))
            return [];

        var json = await System.IO.File.ReadAllTextAsync(path);

        json = Regex.Replace(
            json,
            """
            ("[^"]+"\s*:\s*")(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?)(?!Z|[+-]\d{2}:\d{2})(")
            """,
            "$1$2Z$3");

        return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? [];
    }

    private static async Task SeedEntityAsync<T>(
        ApplicationDbContext context,
        string fileName) where T : class
    {
        var dbSet = context.Set<T>();

        if (await dbSet.AnyAsync())
        {
            Console.WriteLine($"Skipped {typeof(T).Name}: table is not empty.");
            return;
        }

        var data = await ReadJsonAsync<T>(fileName);

        if (data.Count == 0)
        {
            Console.WriteLine($"No data found in {fileName}.");
            return;
        }

        await dbSet.AddRangeAsync(data);
        await context.SaveChangesAsync();

        Console.WriteLine($"Seeded {data.Count} {typeof(T).Name} records.");
    }

    // Identity Roles
    private static async Task SeedRolesAsync(
        RoleManager<IdentityRole> roleManager)
    {
        if (await roleManager.Roles.AnyAsync())
        {
            Console.WriteLine("Skipped Roles: table is not empty.");
            return;
        }

        var roles = await ReadJsonAsync<IdentityRole>("role.json");

        foreach (var role in roles)
        {
            var result = await roleManager.CreateAsync(role);

            if (!result.Succeeded)
            {
                throw new Exception(
                    $"Failed to create role {role.Name}: " +
                    string.Join(", ",
                        result.Errors.Select(e => e.Description)));
            }
        }

        Console.WriteLine($"Seeded {roles.Count} roles.");
    }

    // Identity Users
    private static async Task SeedUsersAsync(
        UserManager<ApplicationUser> userManager)
    {
        if (await userManager.Users.AnyAsync())
        {
            Console.WriteLine("Skipped Users: table is not empty.");
            return;
        }

        var users = await ReadJsonAsync<ApplicationUser>("user.json");

        foreach (var user in users)
        {
            var result = await userManager.CreateAsync(user);

            if (!result.Succeeded)
            {
                throw new Exception(
                    $"Failed to create user {user.Email}: " +
                    string.Join(", ",
                        result.Errors.Select(e => e.Description)));
            }
        }

        Console.WriteLine($"Seeded {users.Count} users.");
    }

    // Identity UserRoles
    private static async Task SeedUserRolesAsync(
        ApplicationDbContext context)
    {
        if (await context.UserRoles.AnyAsync())
        {
            Console.WriteLine("Skipped UserRoles: table is not empty.");
            return;
        }

        var userRoles = await ReadJsonAsync<SeedUserRole>(
            "user_role.json");

        if (userRoles.Count == 0)
            return;

        // Validate referenced users and roles.
        foreach (var item in userRoles)
        {
            var userExists = await context.Users
                .AnyAsync(x => x.Id == item.UserId);

            var roleExists = await context.Roles
                .AnyAsync(x => x.Id == item.RoleId);

            if (!userExists)
                throw new Exception($"User {item.UserId} does not exist.");

            if (!roleExists)
                throw new Exception($"Role {item.RoleId} does not exist.");
        }

        var entities = userRoles.Select(x =>
            new IdentityUserRole<string>
            {
                UserId = x.UserId,
                RoleId = x.RoleId
            }).ToList();

        await context.UserRoles.AddRangeAsync(entities);
        await context.SaveChangesAsync();

        Console.WriteLine($"Seeded {entities.Count} user roles.");
    }

    // Main seeding method
    public static async Task SeedAsync(
        IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();

        var context = scope.ServiceProvider
            .GetRequiredService<ApplicationDbContext>();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var roleManager = scope.ServiceProvider
            .GetRequiredService<RoleManager<IdentityRole>>();

        // Identity
        await SeedRolesAsync(roleManager);
        await SeedUsersAsync(userManager);
        await SeedUserRolesAsync(context);

        // Quiz content
        await SeedEntityAsync<Quiz>(
            context, "quiz.json");

        await SeedEntityAsync<Content>(
            context, "content.json");

        await SeedEntityAsync<Question>(
            context, "question.json");

        await SeedEntityAsync<Answer>(
            context, "answer.json");

        // History
        await SeedEntityAsync<QuizHistory>(
            context, "history.json");

        await SeedEntityAsync<UserAnswer>(
            context, "user_answer.json");

        Console.WriteLine("Database seeding completed.");
    }

    private sealed class SeedUserRole
    {
        public required string UserId { get; set; }
        public required string RoleId { get; set; }
    }
}
