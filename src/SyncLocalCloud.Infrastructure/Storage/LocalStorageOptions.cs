namespace SyncLocalCloud.Infrastructure.Storage;

public sealed class LocalStorageOptions
{
    public const string SectionName = "LocalStorage";

   
    public string StorageRootPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SyncLocalCloud",
        "StorageRoot");
}
