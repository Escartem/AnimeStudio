using System.Collections.Generic;
using System.Threading.Tasks;

namespace AssetIndex
{
    public abstract class IndexSource
    {
        public abstract string Title { get; }
        public abstract string[] Games { get; }
        public abstract string About { get; }
        public abstract Repository Repository { get; }
        // in the folder of the plugin, empty for the folder itself
        public abstract string Folder { get; }

        // The newest first. Repository.AddFilesAsync adds the sizes.
        public abstract Task<List<RemoteVersion>> GetVersionsAsync(Repository repository);

        public abstract AssetPaths CreatePaths();

        public abstract string Find(IndexFile index, string container, string sourcePath);

        // A JSON file that older versions read from the maps folder, and the version it is a copy of.
        public virtual (string File, string Version)? OldFile => null;
    }
}
