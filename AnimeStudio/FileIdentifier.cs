using System;

namespace AnimeStudio
{
    public sealed record FileIdentifier(string fileName, Guid guid, int type)
    {
        //type: enum { kNonAssetType = 0, kDeprecatedCachedAssetType = 1, kSerializedAssetType = 2, kMetaAssetType = 3 };
    }
}
