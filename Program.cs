using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using UserManagementAPI;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddOutputCache();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Logging is outermost so it captures the final status code after error handling resolves
app.Use(async (context, next) =>
{
    var method = context.Request.Method;
    var path = context.Request.Path;
    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("HttpLogger");

    logger.LogInformation("Request: {Method} {Path}", method, path);

    await next();

    var statusCode = context.Response.StatusCode;
    logger.LogInformation("Response: {Method} {Path} — {StatusCode}", method, path, statusCode);
});

app.UseMiddleware<ErrorHandlingMiddleware>();

app.UseMiddleware<AuthenticationMiddleware>();

app.UseHttpsRedirection();

app.UseOutputCache();

var users = new ConcurrentDictionary<int, User>();
var nextId = 0;

// GET all users with pagination, filtering, and search
app.MapGet("/users", (int? page, int? pageSize, string? department, string? search) =>
{
    const int defaultPageSize = 20;
    const int maxPageSize = 100;

    var currentPage = page is > 0 ? page.Value : 1;
    var currentPageSize = pageSize is > 0 ? Math.Min(pageSize.Value, maxPageSize) : defaultPageSize;

    IEnumerable<User> query = users.Values;

    // Filter by department
    if (!string.IsNullOrWhiteSpace(department))
        query = query.Where(u => string.Equals(u.Department, department, StringComparison.OrdinalIgnoreCase));

    // Search by name or email
    if (!string.IsNullOrWhiteSpace(search))
        query = query.Where(u =>
            u.FirstName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            u.LastName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            u.Email.Contains(search, StringComparison.OrdinalIgnoreCase));

    // Materialize once to avoid double enumeration
    var filtered = query.OrderBy(u => u.Id).ToList();
    var totalCount = filtered.Count;
    var totalPages = (int)Math.Ceiling(totalCount / (double)currentPageSize);
    var items = filtered
        .Skip((currentPage - 1) * currentPageSize)
        .Take(currentPageSize)
        .ToList();

    return Results.Ok(new
    {
        data = items,
        pagination = new
        {
            currentPage,
            pageSize = currentPageSize,
            totalCount,
            totalPages
        }
    });
})
.WithName("GetUsers")
.CacheOutput(p => p.Expire(TimeSpan.FromSeconds(5)));

// GET user by ID
app.MapGet("/users/{id:int}", (int id) =>
{
    if (id <= 0)
        return Results.BadRequest(new { error = "ID must be a positive integer." });

    return users.TryGetValue(id, out var user)
        ? Results.Ok(user)
        : Results.NotFound(new { error = $"User with ID {id} not found." });
})
.WithName("GetUserById");

// POST create a new user
app.MapPost("/users", (User user) =>
{
    var errors = ValidateUser(user);
    if (errors.Count > 0)
        return Results.ValidationProblem(errors);

    user.Id = Interlocked.Increment(ref nextId);
    if (!users.TryAdd(user.Id, user))
        return Results.Json(new { error = "Failed to create user. Please try again." }, statusCode: 500);

    return Results.Created($"/users/{user.Id}", user);
})
.WithName("CreateUser");

// PUT update an existing user
app.MapPut("/users/{id:int}", (int id, User updatedUser) =>
{
    if (id <= 0)
        return Results.BadRequest(new { error = "ID must be a positive integer." });

    if (!users.TryGetValue(id, out var existing))
        return Results.NotFound(new { error = $"User with ID {id} not found." });

    var errors = ValidateUser(updatedUser);
    if (errors.Count > 0)
        return Results.ValidationProblem(errors);

    updatedUser.Id = id;
    if (!users.TryUpdate(id, updatedUser, existing))
        return Results.Json(new { error = "Failed to update user. It may have been modified concurrently." }, statusCode: 409);

    return Results.Ok(updatedUser);
})
.WithName("UpdateUser");

// DELETE remove a user
app.MapDelete("/users/{id:int}", (int id) =>
{
    if (id <= 0)
        return Results.BadRequest(new { error = "ID must be a positive integer." });

    if (!users.TryRemove(id, out _))
        return Results.NotFound(new { error = $"User with ID {id} not found." });

    return Results.NoContent();
})
.WithName("DeleteUser");

// Fallback routes for non-integer IDs — return friendly error instead of generic 404
app.MapGet("/users/{id}", (string id) =>
    Results.BadRequest(new { error = "ID must be a positive integer." }));

app.MapPut("/users/{id}", (string id) =>
    Results.BadRequest(new { error = "ID must be a positive integer." }));

app.MapDelete("/users/{id}", (string id) =>
    Results.BadRequest(new { error = "ID must be a positive integer." }));

app.Run();

static Dictionary<string, string[]> ValidateUser(User user)
{
    var context = new ValidationContext(user);
    var results = new List<ValidationResult>();
    Validator.TryValidateObject(user, context, results, validateAllProperties: true);

    // Also reject whitespace-only strings for required fields
    if (string.IsNullOrWhiteSpace(user.FirstName))
        results.Add(new ValidationResult("FirstName must not be empty or whitespace.", ["FirstName"]));
    if (string.IsNullOrWhiteSpace(user.LastName))
        results.Add(new ValidationResult("LastName must not be empty or whitespace.", ["LastName"]));
    if (string.IsNullOrWhiteSpace(user.Email))
        results.Add(new ValidationResult("Email must not be empty or whitespace.", ["Email"]));

    var errors = new Dictionary<string, List<string>>();
    foreach (var r in results)
    {
        var field = r.MemberNames.FirstOrDefault();
        if (field is null) continue;
        if (!errors.TryGetValue(field, out var list))
        {
            list = [];
            errors[field] = list;
        }
        list.Add(r.ErrorMessage ?? "Invalid value.");
    }

    return errors.ToDictionary(e => e.Key, e => e.Value.ToArray());
}
