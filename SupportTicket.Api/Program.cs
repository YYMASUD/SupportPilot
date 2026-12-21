using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SupportTicket.Api.Data;
using SupportTicket.Api.Models;
using SupportTicket.Api.ML;
using SupportTicket.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32) throw new InvalidOperationException("Jwt:Key must be supplied through configuration and contain at least 32 characters.");
var connectionString = builder.Configuration.GetConnectionString("Default") ?? "Data Source=supportpilot.db";
builder.Services.AddDbContext<AppDbContext>(options => { if (connectionString.Contains("Host=", StringComparison.OrdinalIgnoreCase)) options.UseNpgsql(connectionString); else options.UseSqlite(connectionString, sqlite => sqlite.CommandTimeout(30)); });
builder.Services.AddSingleton<TicketClassifier>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();
if (!string.IsNullOrWhiteSpace(builder.Configuration["Email:SmtpHost"])) builder.Services.AddSingleton<IEmailService, SmtpEmailService>();
else builder.Services.AddSingleton<IEmailService, LoggingEmailService>();
builder.Services.AddHostedService<TokenCleanupService>();
builder.Services.AddSingleton<MlTicketClassifier>();
builder.Services.AddSingleton<MlTrainingService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MlTrainingService>());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>();
builder.Services.AddRateLimiter(options => { options.RejectionStatusCode = StatusCodes.Status429TooManyRequests; options.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 100, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })); });
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters { ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true, ValidIssuer = builder.Configuration["Jwt:Issuer"], ValidAudience = builder.Configuration["Jwt:Audience"], IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)) };
    options.Events = new JwtBearerEvents { OnTokenValidated = async context =>
    {
        var jti = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Jti);
        if (jti is null) { context.Fail("Token identifier is missing."); return; }
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        if (await db.RevokedAccessTokens.AnyAsync(t => t.Jti == jti)) context.Fail("Token has been revoked.");
    }};
});
builder.Services.AddAuthorization();

var app = builder.Build();
string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
string NewRefreshToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
JwtSecurityToken CreateAccessToken(AppUser user, IConfiguration config) => new(config["Jwt:Issuer"], config["Jwt:Audience"], [new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")), new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.Name), new Claim(ClaimTypes.Role, user.Role)], expires: DateTime.UtcNow.AddMinutes(30), signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!)), SecurityAlgorithms.HmacSha256));
bool ValidFileSignature(IFormFile file, string extension)
{
    using var stream = file.OpenReadStream();
    var buffer = new byte[16]; var read = stream.Read(buffer, 0, buffer.Length);
    return extension switch
    {
        ".pdf" => read >= 5 && buffer[0] == 0x25 && buffer[1] == 0x50 && buffer[2] == 0x44 && buffer[3] == 0x46 && buffer[4] == 0x2D,
        ".png" => read >= 8 && buffer[0] == 0x89 && buffer[1] == 0x50 && buffer[2] == 0x4E && buffer[3] == 0x47,
        ".jpg" or ".jpeg" => read >= 3 && buffer[0] == 0xFF && buffer[1] == 0xD8 && buffer[2] == 0xFF,
        ".txt" => read > 0 && !buffer.Take(read).Contains((byte)0),
        _ => false
    };
}
string SafeContentType(string extension) => extension switch { ".pdf" => "application/pdf", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".txt" => "text/plain; charset=utf-8", _ => "application/octet-stream" };
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
    // Keep startup tolerant of databases created before the access-token revocation migration was deployed.
    if (db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true)
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS RevokedAccessTokens (Id INTEGER NOT NULL CONSTRAINT PK_RevokedAccessTokens PRIMARY KEY AUTOINCREMENT, Jti TEXT NOT NULL, ExpiresAt TEXT NOT NULL);");
    else
        db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS \"RevokedAccessTokens\" (\"Id\" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"Jti\" text NOT NULL, \"ExpiresAt\" timestamp with time zone NOT NULL);");
    var seedEmail = builder.Configuration["SeedAdmin:Email"];
    var seedPassword = builder.Configuration["SeedAdmin:Password"];
    if (!string.IsNullOrWhiteSpace(seedEmail) && !string.IsNullOrWhiteSpace(seedPassword) && !db.Users.Any())
    {
        db.Users.Add(new AppUser { Name = "System Admin", Email = seedEmail.Trim().ToLowerInvariant(), PasswordHash = BCrypt.Net.BCrypt.HashPassword(seedPassword), Role = "Admin" });
        db.SaveChanges();
    }
    if (app.Environment.IsDevelopment() && !db.Tickets.Any())
    {
        db.Tickets.AddRange(
            new Ticket { Title = "Cannot log in", Description = "The password reset link is not working.", Category = "Account Access", Priority = "High", Department = "Technical Support", Confidence = .91 },
            new Ticket { Title = "Charged twice", Description = "I see two charges for the same order.", Category = "Billing", Priority = "Medium", Department = "Billing", Confidence = .88 });
        db.SaveChanges();
    }
}
if (app.Environment.IsDevelopment())
{
    app.UseSwagger(); app.UseSwaggerUI();
}
app.UseExceptionHandler("/error");
if (!app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Https:RedirectInDevelopment")) app.UseHttpsRedirection();
app.UseDefaultFiles(); app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication(); app.UseAuthorization();
app.MapHealthChecks("/health");
app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));
app.MapHealthChecks("/health/ready");
app.MapGet("/error", () => Results.Problem("An unexpected error occurred."));

app.MapPost("/api/auth/register", async (RegisterRequest request, AppDbContext db, IEmailService email, IConfiguration config) =>
{
    if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 12 || !request.Password.Any(char.IsUpper) || !request.Password.Any(char.IsLower) || !request.Password.Any(char.IsDigit)) return Results.BadRequest(new { message = "Name, email, and a password of at least 12 characters with upper, lower, and numeric characters are required." });
    if (await db.Users.AnyAsync(u => u.Email == request.Email.Trim().ToLowerInvariant())) return Results.Conflict(new { message = "Email is already registered." });
    var user = new AppUser { Name = request.Name.Trim(), Email = request.Email.Trim().ToLowerInvariant(), PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password), Role = "Customer", EmailVerified = false };
    db.Users.Add(user); await db.SaveChangesAsync();
    var token = NewRefreshToken();
    db.EmailTokens.Add(new EmailToken { UserId = user.Id, TokenHash = HashToken(token), Purpose = "EmailVerification", ExpiresAt = DateTime.UtcNow.AddHours(24) });
    await db.SaveChangesAsync();
    var publicUrl = (config["App:PublicUrl"] ?? "http://localhost:5000").TrimEnd('/');
    try { await email.SendAsync(user.Email, "Verify your SupportPilot email", $"Verify token: {token}\nVerification link: {publicUrl}/?verify={Uri.EscapeDataString(token)}"); }
    catch (Exception ex) { app.Logger.LogWarning(ex, "Verification email could not be sent to {Email}", user.Email); }
    return Results.Ok(new { user.Id, user.Name, user.Email, user.Role, requiresVerification = true });
});
app.MapPost("/api/auth/resend-verification", async (PasswordResetRequest request, AppDbContext db, IEmailService email, IConfiguration config) =>
{
    var user = await db.Users.SingleOrDefaultAsync(u => u.Email == request.Email.Trim().ToLowerInvariant());
    if (user is not null && !user.EmailVerified)
    {
        var token = NewRefreshToken(); db.EmailTokens.Add(new EmailToken { UserId = user.Id, TokenHash = HashToken(token), Purpose = "EmailVerification", ExpiresAt = DateTime.UtcNow.AddHours(24) }); await db.SaveChangesAsync();
        var publicUrl = (config["App:PublicUrl"] ?? "http://localhost:5000").TrimEnd('/');
        await email.SendAsync(user.Email, "Verify your SupportPilot email", $"Verify token: {token}\nVerification link: {publicUrl}/?verify={Uri.EscapeDataString(token)}");
    }
    return Results.Accepted();
});
app.MapPost("/api/auth/login", async (LoginRequest request, AppDbContext db, IConfiguration config) =>
{
    var user = await db.Users.SingleOrDefaultAsync(u => u.Email == request.Email.Trim().ToLowerInvariant());
    if (user is null) return Results.Unauthorized();
    if (user.LockoutUntil > DateTime.UtcNow) return Results.Json(new { message = "Account temporarily locked." }, statusCode: StatusCodes.Status423Locked);
    if (!BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
    {
        user.FailedLoginCount++;
        if (user.FailedLoginCount >= 5) { user.LockoutUntil = DateTime.UtcNow.AddMinutes(15); user.FailedLoginCount = 0; }
        await db.SaveChangesAsync();
        return Results.Unauthorized();
    }
    if (!user.EmailVerified) return Results.Json(new { message = "Please verify your email before signing in." }, statusCode: StatusCodes.Status403Forbidden);
    user.FailedLoginCount = 0; user.LockoutUntil = null; await db.SaveChangesAsync();
    var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.Name), new Claim(ClaimTypes.Role, user.Role) };
    var token = CreateAccessToken(user, config); var refresh = NewRefreshToken();
    db.RefreshTokens.Add(new RefreshToken { UserId = user.Id, TokenHash = HashToken(refresh), ExpiresAt = DateTime.UtcNow.AddDays(14) }); await db.SaveChangesAsync();
    return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(token), refreshToken = refresh, user = new { user.Id, user.Name, user.Email, user.Role } });
});

app.MapPost("/api/auth/verify-email", async (VerifyEmailRequest request, AppDbContext db) =>
{
    var hash = HashToken(request.Token);
    var token = await db.EmailTokens.SingleOrDefaultAsync(t => t.TokenHash == hash && t.Purpose == "EmailVerification" && t.UsedAt == null);
    if (token is null || token.ExpiresAt <= DateTime.UtcNow) return Results.BadRequest(new { message = "Invalid or expired verification token." });
    var user = await db.Users.FindAsync(token.UserId); if (user is null) return Results.BadRequest();
    user.EmailVerified = true; token.UsedAt = DateTime.UtcNow; await db.SaveChangesAsync(); return Results.Ok(new { message = "Email verified. You can sign in now." });
});
app.MapPost("/api/auth/logout", async (RefreshRequest request, AppDbContext db, HttpContext httpContext) =>
{
    if (!string.IsNullOrWhiteSpace(request.RefreshToken))
    {
        var hash = HashToken(request.RefreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash);
        if (stored is not null && stored.RevokedAt is null) { stored.RevokedAt = DateTime.UtcNow; await db.SaveChangesAsync(); }
    }
    if (httpContext.User.Identity?.IsAuthenticated == true)
    {
        var jti = httpContext.User.FindFirstValue(JwtRegisteredClaimNames.Jti);
        if (jti is not null && !await db.RevokedAccessTokens.AnyAsync(t => t.Jti == jti))
        {
            var expiry = DateTime.UtcNow.AddMinutes(30);
            var exp = httpContext.User.FindFirstValue(JwtRegisteredClaimNames.Exp);
            if (long.TryParse(exp, out var unix)) expiry = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
            db.RevokedAccessTokens.Add(new RevokedAccessToken { Jti = jti, ExpiresAt = expiry });
            await db.SaveChangesAsync();
        }
    }
    return Results.NoContent();
});
app.MapPost("/api/auth/logout-all", async (AppDbContext db, HttpContext httpContext) =>
{
    var userId = int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    foreach (var token in await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync()) token.RevokedAt = DateTime.UtcNow;
    var jti = httpContext.User.FindFirstValue(JwtRegisteredClaimNames.Jti);
    if (jti is not null && !await db.RevokedAccessTokens.AnyAsync(t => t.Jti == jti)) db.RevokedAccessTokens.Add(new RevokedAccessToken { Jti = jti, ExpiresAt = DateTime.UtcNow.AddMinutes(30) });
    await db.SaveChangesAsync(); return Results.NoContent();
}).RequireAuthorization();
app.MapPost("/api/auth/password-reset", async (PasswordResetRequest request, AppDbContext db, IEmailService email) =>
{
    var user = await db.Users.SingleOrDefaultAsync(u => u.Email == request.Email.Trim().ToLowerInvariant());
    if (user is not null)
    {
        var token = NewRefreshToken(); db.EmailTokens.Add(new EmailToken { UserId = user.Id, TokenHash = HashToken(token), Purpose = "PasswordReset", ExpiresAt = DateTime.UtcNow.AddMinutes(30) }); await db.SaveChangesAsync();
        try { await email.SendAsync(user.Email, "SupportPilot password reset", $"Reset token: {token}"); } catch (Exception ex) { app.Logger.LogWarning(ex, "Password reset email could not be sent to {Email}", user.Email); }
    }
    return Results.Accepted();
});
app.MapPost("/api/auth/password-reset/confirm", async (PasswordResetConfirmRequest request, AppDbContext db) =>
{
    if (request.NewPassword.Length < 12 || !request.NewPassword.Any(char.IsUpper) || !request.NewPassword.Any(char.IsLower) || !request.NewPassword.Any(char.IsDigit)) return Results.BadRequest(new { message = "Password does not meet requirements." });
    var resetHash = HashToken(request.Token);
    var token = await db.EmailTokens.SingleOrDefaultAsync(t => t.TokenHash == resetHash && t.Purpose == "PasswordReset" && t.UsedAt == null);
    if (token is null || token.ExpiresAt <= DateTime.UtcNow) return Results.BadRequest(new { message = "Invalid or expired reset token." });
    var user = await db.Users.FindAsync(token.UserId); if (user is null) return Results.BadRequest(); user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword); token.UsedAt = DateTime.UtcNow; await db.SaveChangesAsync(); return Results.Ok();
});
app.MapPost("/api/auth/refresh", async (RefreshRequest request, AppDbContext db, IConfiguration config) =>
{
    var refreshHash = HashToken(request.RefreshToken);
    var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == refreshHash);
    if (stored is null || stored.RevokedAt is not null || stored.ExpiresAt <= DateTime.UtcNow) return Results.Unauthorized();
    stored.RevokedAt = DateTime.UtcNow;
    var user = await db.Users.FindAsync(stored.UserId); if (user is null) return Results.Unauthorized();
    var refresh = NewRefreshToken(); db.RefreshTokens.Add(new RefreshToken { UserId = user.Id, TokenHash = HashToken(refresh), ExpiresAt = DateTime.UtcNow.AddDays(14) }); await db.SaveChangesAsync();
    return Results.Ok(new { token = new JwtSecurityTokenHandler().WriteToken(CreateAccessToken(user, config)), refreshToken = refresh });
});

var tickets = app.MapGroup("/api/tickets").RequireAuthorization();
tickets.MapGet("/paged", async (int? page, int? pageSize, string? q, TicketStatus? status, string? priority, AppDbContext db, HttpContext httpContext) =>
{
    var currentPage = Math.Max(1, page ?? 1); var size = Math.Clamp(pageSize ?? 25, 1, 100); var query = db.Tickets.Include(t => t.Comments).AsQueryable();
    if (httpContext.User.IsInRole("Customer")) query = query.Where(t => t.CustomerId == int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!));
    if (!string.IsNullOrWhiteSpace(q)) query = query.Where(t => t.Title.Contains(q) || t.Description.Contains(q));
    if (status is not null) query = query.Where(t => t.Status == status);
    if (!string.IsNullOrWhiteSpace(priority)) query = query.Where(t => t.Priority == priority);
    var total = await query.CountAsync(); var items = await query.OrderByDescending(t => t.CreatedAt).Skip((currentPage - 1) * size).Take(size).ToListAsync(); return Results.Ok(new { page = currentPage, pageSize = size, total, items });
});
tickets.MapGet("", async (int? page, int? pageSize, string? q, TicketStatus? status, string? priority, AppDbContext db, HttpContext httpContext) =>
{
    var query = db.Tickets.Include(t => t.Comments).AsQueryable();
    if (httpContext.User.IsInRole("Customer")) { var userId = int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!); query = query.Where(t => t.CustomerId == userId); }
    if (!string.IsNullOrWhiteSpace(q)) query = query.Where(t => t.Title.Contains(q) || t.Description.Contains(q));
    if (status is not null) query = query.Where(t => t.Status == status); if (!string.IsNullOrWhiteSpace(priority)) query = query.Where(t => t.Priority == priority);
    var total = await query.CountAsync(); var currentPage = Math.Max(1, page ?? 1); var size = Math.Clamp(pageSize ?? 25, 1, 100);
    var items = await query.OrderByDescending(t => t.CreatedAt).Skip((currentPage - 1) * size).Take(size).ToListAsync();
    return Results.Ok(new { page = currentPage, pageSize = size, total, items });
});
tickets.MapGet("/{id:int}", async (int id, AppDbContext db, HttpContext httpContext) =>
{
    var ticket = await db.Tickets.Include(t => t.Comments).FirstOrDefaultAsync(t => t.Id == id);
    if (ticket is null) return Results.NotFound();
    if (httpContext.User.IsInRole("Customer") && ticket.CustomerId != int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!)) return Results.Forbid();
    return Results.Ok(ticket);
});
tickets.MapPost("", async (CreateTicketRequest request, AppDbContext db, TicketClassifier classifier, MlTicketClassifier mlClassifier, HttpContext httpContext) =>
{
    if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Description)) return Results.BadRequest(new { message = "Title and description are required." });
    var prediction = classifier.Predict(request.Title, request.Description);
    var mlCategory = mlClassifier.Predict($"{request.Title} {request.Description}");
    if (!string.IsNullOrWhiteSpace(mlCategory)) prediction = prediction with { Category = mlCategory, Confidence = Math.Max(prediction.Confidence, .75) };
    var userId = int.TryParse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedUserId) ? parsedUserId : (int?)null;
    var ticket = new Ticket { Title = request.Title.Trim(), Description = request.Description.Trim(), Category = prediction.Category, Priority = prediction.Priority, Department = prediction.Department, Confidence = prediction.Confidence, CustomerId = userId };
    db.Tickets.Add(ticket); db.AuditLogs.Add(new AuditLog { UserId = userId, Action = "TicketCreated", EntityType = "Ticket", Details = ticket.Title }); await db.SaveChangesAsync(); return Results.Created($"/api/tickets/{ticket.Id}", ticket);
});
tickets.MapPatch("/{id:int}/status", async (int id, UpdateStatusRequest request, AppDbContext db, HttpContext httpContext) =>
{
    var ticket = await db.Tickets.FindAsync(id); if (ticket is null) return Results.NotFound();
    if (httpContext.User.IsInRole("Customer")) { if (ticket.CustomerId != int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!)) return Results.Forbid(); if (request.Status is not TicketStatus.Closed) return Results.Forbid(); }
    ticket.Status = request.Status; ticket.UpdatedAt = DateTime.UtcNow; if (request.Status is TicketStatus.Resolved or TicketStatus.Closed) ticket.ResolvedAt = DateTime.UtcNow; db.AuditLogs.Add(new AuditLog { UserId = int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!), Action = "TicketStatusChanged", EntityType = "Ticket", EntityId = id, Details = request.Status.ToString() }); await db.SaveChangesAsync(); return Results.Ok(ticket);
});
tickets.MapPost("/{id:int}/comments", async (int id, AddCommentRequest request, AppDbContext db, HttpContext httpContext) =>
{
    if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 4000) return Results.BadRequest(new { message = "Comment must contain 1-4000 characters." });
    var ticket = await db.Tickets.FindAsync(id); if (ticket is null) return Results.NotFound();
    if (httpContext.User.IsInRole("Customer") && ticket.CustomerId != int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!)) return Results.Forbid();
    var comment = new TicketComment { TicketId = id, AuthorName = httpContext.User.Identity?.Name ?? "User", Message = request.Message.Trim() }; db.TicketComments.Add(comment); db.AuditLogs.Add(new AuditLog { UserId = int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!), Action = "CommentAdded", EntityType = "Ticket", EntityId = id }); await db.SaveChangesAsync(); return Results.Ok(comment);
});

app.MapPatch("/api/tickets/{id:int}/assign", async (int id, AssignTicketRequest request, AppDbContext db) => { var ticket = await db.Tickets.FindAsync(id); if (ticket is null) return Results.NotFound(); if (request.AgentId is not null && !await db.Users.AnyAsync(u => u.Id == request.AgentId && u.Role == "Agent")) return Results.BadRequest(new { message = "Agent not found." }); ticket.AssignedAgentId = request.AgentId; ticket.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync(); return Results.Ok(ticket); }).RequireAuthorization(policy => policy.RequireRole("Admin", "Agent"));
app.MapPatch("/api/tickets/{id:int}/prediction", async (int id, CorrectPredictionRequest request, AppDbContext db) => { var ticket = await db.Tickets.FindAsync(id); if (ticket is null) return Results.NotFound(); ticket.Category = request.Category.Trim(); ticket.Priority = request.Priority.Trim(); ticket.Department = request.Department.Trim(); ticket.Confidence = 1; ticket.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync(); return Results.Ok(ticket); }).RequireAuthorization(policy => policy.RequireRole("Admin", "Agent"));
app.MapGet("/api/users/agents", async (AppDbContext db) => Results.Ok(await db.Users.Where(u => u.Role == "Agent").Select(u => new { u.Id, u.Name, u.Email }).ToListAsync())).RequireAuthorization(policy => policy.RequireRole("Admin", "Agent"));
app.MapGet("/api/users", async (AppDbContext db) => Results.Ok(await db.Users.Select(u => new { u.Id, u.Name, u.Email, u.Role }).OrderBy(u => u.Name).ToListAsync())).RequireAuthorization(policy => policy.RequireRole("Admin"));
app.MapPatch("/api/users/{id:int}/role", async (int id, UpdateUserRoleRequest request, AppDbContext db) => { if (request.Role is not ("Admin" or "Agent" or "Customer")) return Results.BadRequest(new { message = "Invalid role." }); var user = await db.Users.FindAsync(id); if (user is null) return Results.NotFound(); user.Role = request.Role; await db.SaveChangesAsync(); return Results.Ok(new { user.Id, user.Name, user.Email, user.Role }); }).RequireAuthorization(policy => policy.RequireRole("Admin"));
app.MapPost("/api/ml/train", (MlTrainingService training) => training.TryQueue() ? Results.Accepted("/api/ml/training", new { status = "queued" }) : Results.Conflict(new { status = training.Status.Status, message = "A training job is already active." })).RequireAuthorization(policy => policy.RequireRole("Admin"));
app.MapGet("/api/ml/training", (MlTrainingService training) => Results.Ok(training.Status)).RequireAuthorization(policy => policy.RequireRole("Admin"));
app.MapGet("/api/ml/status", (MlTicketClassifier classifier, MlTrainingService training) => Results.Ok(new { trained = classifier.IsTrained, training = training.Status })).RequireAuthorization();
app.MapGet("/api/audit", async (int? page, int? pageSize, string? action, int? userId, DateTime? from, DateTime? to, AppDbContext db) =>
{
    var currentPage = Math.Max(1, page ?? 1); var size = Math.Clamp(pageSize ?? 50, 1, 200); var query = db.AuditLogs.AsQueryable();
    if (!string.IsNullOrWhiteSpace(action)) query = query.Where(a => a.Action == action);
    if (userId.HasValue) query = query.Where(a => a.UserId == userId);
    if (from.HasValue) query = query.Where(a => a.CreatedAt >= from.Value);
    if (to.HasValue) query = query.Where(a => a.CreatedAt < to.Value);
    var total = await query.CountAsync(); var items = await query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).Skip((currentPage - 1) * size).Take(size).ToListAsync();
    return Results.Ok(new { page = currentPage, pageSize = size, total, items });
}).RequireAuthorization(policy => policy.RequireRole("Admin"));
app.MapGet("/api/ml/versions", async (AppDbContext db) => Results.Ok(await db.ModelVersions.OrderByDescending(m => m.CreatedAt).Take(50).ToListAsync())).RequireAuthorization(policy => policy.RequireRole("Admin"));
app.MapGet("/api/tickets/{id:int}/attachments", async (int id, AppDbContext db, HttpContext httpContext) =>
{
    var ticket = await db.Tickets.FindAsync(id); if (ticket is null) return Results.NotFound();
    if (httpContext.User.IsInRole("Customer") && ticket.CustomerId != int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!)) return Results.Forbid();
    return Results.Ok(await db.TicketAttachments.Where(a => a.TicketId == id).OrderByDescending(a => a.CreatedAt).Select(a => new { a.Id, a.TicketId, a.FileName, a.ContentType, a.Size, a.CreatedAt }).ToListAsync());
}).RequireAuthorization();
app.MapPost("/api/tickets/{id:int}/attachments", async (int id, IFormFile file, AppDbContext db, IFileStorage storage, HttpContext httpContext) =>
{
    if (file.Length == 0 || file.Length > 10 * 1024 * 1024) return Results.BadRequest(new { message = "File must be between 1 byte and 10 MB." });
    var ticket = await db.Tickets.FindAsync(id); if (ticket is null) return Results.NotFound();
    var userId = int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    if (httpContext.User.IsInRole("Customer") && ticket.CustomerId != userId) return Results.Forbid();
    var allowed = new[] { ".pdf", ".png", ".jpg", ".jpeg", ".txt" }; var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
    if (!allowed.Contains(extension)) return Results.BadRequest(new { message = "File type is not allowed." });
    if (!ValidFileSignature(file, extension)) return Results.BadRequest(new { message = "File content does not match its extension." });
    await using var stream = file.OpenReadStream(); var storedName = await storage.SaveAsync(stream, extension);
    var attachment = new TicketAttachment { TicketId = id, FileName = Path.GetFileName(file.FileName), ContentType = SafeContentType(extension), StoragePath = storedName, Size = file.Length };
    db.TicketAttachments.Add(attachment); db.AuditLogs.Add(new AuditLog { UserId = userId, Action = "AttachmentUploaded", EntityType = "Ticket", EntityId = id, Details = attachment.FileName }); await db.SaveChangesAsync();
    return Results.Created($"/api/tickets/{id}/attachments/{attachment.Id}", new { attachment.Id, attachment.TicketId, attachment.FileName, attachment.ContentType, attachment.Size, attachment.CreatedAt });
}).DisableAntiforgery().RequireAuthorization();
app.MapGet("/api/tickets/{id:int}/attachments/{attachmentId:int}", async (int id, int attachmentId, AppDbContext db, IFileStorage storage, HttpContext httpContext) =>
{
    var ticket = await db.Tickets.FindAsync(id); if (ticket is null) return Results.NotFound();
    if (httpContext.User.IsInRole("Customer") && ticket.CustomerId != int.Parse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)!)) return Results.Forbid();
    var attachment = await db.TicketAttachments.FirstOrDefaultAsync(a => a.Id == attachmentId && a.TicketId == id); if (attachment is null) return Results.NotFound();
    try { var stream = storage.OpenRead(attachment.StoragePath); return Results.File(stream, attachment.ContentType, attachment.FileName, enableRangeProcessing: true); }
    catch (FileNotFoundException) { return Results.NotFound(); }
}).RequireAuthorization();
app.MapGet("/api/dashboard/summary", async (AppDbContext db) => { var all = await db.Tickets.ToListAsync(); return Results.Ok(new { total = all.Count, open = all.Count(t => t.Status is not TicketStatus.Resolved and not TicketStatus.Closed), critical = all.Count(t => t.Priority == "Critical"), resolved = all.Count(t => t.Status is TicketStatus.Resolved or TicketStatus.Closed), categories = all.GroupBy(t => t.Category).ToDictionary(g => g.Key, g => g.Count()) }); }).RequireAuthorization();
app.Run();

public partial class Program;
