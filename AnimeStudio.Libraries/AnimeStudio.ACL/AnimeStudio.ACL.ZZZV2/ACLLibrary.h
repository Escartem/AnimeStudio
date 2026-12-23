#pragma once
#include <cstdint>
#if defined(_WIN32)
#define AS_API(ret_type) extern "C" __declspec(dllexport) ret_type __cdecl
#else
#define AS_API(ret_type) extern "C" __attribute__((visibility("default"))) ret_type
#endif
// Part of AnimeStudio.ACL with the other wrappers, the exports have a ZZZV2_ prefix.
struct zzzv2_decompressed_clip
{
    float* values;
    int values_count;
    float* times;
    int times_count;
};
AS_API(void) ZZZV2_DecompressTracks(void* transform_data, int transform_size,
    void* scalar_data, int scalar_size, void* database_data, int database_size,
    void* bulk_data, int bulk_size, zzzv2_decompressed_clip& out);
AS_API(const char*) ZZZV2_GetLastDecompressError();
AS_API(const char*) ZZZV2_GetLastDecompressInfo();
AS_API(void) ZZZV2_Dispose(zzzv2_decompressed_clip& out);
