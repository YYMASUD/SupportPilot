namespace SupportTicket.Api.Services;

public interface IFileStorage
{
    Task<string> SaveAsync(Stream stream, string extension, CancellationToken cancellationToken = default);
    Stream OpenRead(string storedName);
    void Delete(string storedName);
}

public sealed class LocalFileStorage : IFileStorage
{
    private readonly string _root;
    public LocalFileStorage(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var configured = configuration["Storage:UploadsPath"];
        _root = string.IsNullOrWhiteSpace(configured) ? Path.Combine(environment.ContentRootPath, "uploads") : configured;
        Directory.CreateDirectory(_root);
    }

    public async Task<string> SaveAsync(Stream stream, string extension, CancellationToken cancellationToken = default)
    {
        var storedName = $"{Guid.NewGuid():N}{extension}";
        var path = Path.Combine(_root, storedName);
        await using var target = File.Create(path);
        await stream.CopyToAsync(target, cancellationToken);
        return storedName;
    }

    public Stream OpenRead(string storedName)
    {
        var safeName = Path.GetFileName(storedName);
        if (safeName != storedName) throw new InvalidOperationException("Invalid storage name.");
        return File.OpenRead(Path.Combine(_root, safeName));
    }

    public void Delete(string storedName)
    {
        var safeName = Path.GetFileName(storedName);
        if (safeName != storedName) return;
        var path = Path.Combine(_root, safeName);
        if (File.Exists(path)) File.Delete(path);
    }
}
