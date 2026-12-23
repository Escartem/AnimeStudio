//MIT License
//
//Copyright(c) 2024 Razmoth
//
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this softwareand associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is
//furnished to do so, subject to the following conditions :
//
//The above copyright notice and this permission notice shall be included in all
//copies or substantial portions of the Software.
//
//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
//IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
//FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE
//AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
//LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
//OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
//SOFTWARE.

// acl/ is ACL 2.1.0 patched by HoYo (compressed_tracks_version16::vHoYo). The stock decoder rejects ZZZ clips in
// is_valid() with "Invalid algorithm version".
//
// A ZZZ clip has two compressed_tracks blobs, transform tracks (qvvf) then scalar tracks (float1f). Each one is passed
// on its own.

#include "pch.h"
#include "ACLLibrary.h"

#include <cstring>
#include <exception>
#include <stdexcept>
#include <cstdio>

#define RTM_NO_DEPRECATION
#define ACL_ON_ASSERT_THROW
#define RTM_ON_ASSERT_THROW
#define FMT_UNICODE 0

#include <acl/core/iallocator.h>
#include <acl/core/ansi_allocator.h>
#include <acl/core/compressed_tracks.h>
#include <acl/core/compressed_database.h>

#include <acl/decompression/decompress.h>
#include <acl/decompression/decompression_settings.h>
#include <acl/decompression/database/database.h>
#include <acl/decompression/database/database_settings.h>
#include <acl/decompression/database/database_streamer.h>
#include <acl/decompression/database/null_database_streamer.h>

using namespace acl;

namespace
{
	// ACL checks at compile time that the database and the decompression settings support the same version. The transform
	// and the scalar context share one database_context, so all three take any version and the blob header decides.
	struct hoyo_database_settings : public default_database_settings
	{
		static constexpr compressed_tracks_version16 version_supported() { return compressed_tracks_version16::any; }
	};

	// Only the scalar blob has HoYo's version in the game files (Avatar_*_Ani_*):
	//   transform blob: version 8 (v02_01_99), track_type 12 (qvvf), stock decoder
	//   scalar blob: version 100 (vHoYo), track_type 0 (float1f), HoYo decoder
	// ACL picks its context the same way: stock for <transform, hoyo>, patched for <scalar, hoyo>.
	struct hoyo_transform_decompression_settings : public default_transform_decompression_settings
	{
		using database_settings_type = hoyo_database_settings;
		static constexpr compressed_tracks_version16 version_supported() { return compressed_tracks_version16::any; }
	};

	struct hoyo_scalar_decompression_settings : public default_hoyo_scalar_decompression_settings
	{
		using database_settings_type = hoyo_database_settings;
		// same as hoyo_database_settings, is_hoyo() is still true so the patched scalar context is used
		static constexpr compressed_tracks_version16 version_supported() { return compressed_tracks_version16::any; }
		// The stock checks read the header as a transform_track one and fail on scalar clips. make_compressed_tracks()
		// has already checked the tracks.
		static constexpr bool skip_initialize_safety_checks() { return true; }
	};

	// One frame is num_transform_tracks * QVVF_STRIDE floats followed by num_scalar_tracks floats.
	constexpr uint32_t QVVF_STRIDE = 10;

	// Writes the float buffer that the C# side unpacks. In each frame the transform tracks are at [0, 10*T) and the
	// scalar tracks at [10*T, 10*T + S).
	struct acl_writer : public track_writer
	{
		acl_writer(float* values, uint32_t num_transform_tracks, uint32_t num_scalar_tracks)
			: m_values(values)
			, m_num_transform_tracks(num_transform_tracks)
			, m_num_scalar_tracks(num_scalar_tracks)
			, m_frame(0)
		{
		}

		void set_frame(uint32_t frame) { m_frame = frame; }

		RTM_FORCE_INLINE void RTM_SIMD_CALL write_rotation(uint32_t track_index, rtm::quatf_arg0 rotation)
		{
			rtm::quat_store(rotation, &frame_base()[track_index * QVVF_STRIDE]);
		}

		RTM_FORCE_INLINE void RTM_SIMD_CALL write_translation(uint32_t track_index, rtm::vector4f_arg0 translation)
		{
			rtm::vector_store3(translation, &frame_base()[track_index * QVVF_STRIDE + 4]);
		}

		RTM_FORCE_INLINE void RTM_SIMD_CALL write_scale(uint32_t track_index, rtm::vector4f_arg0 scale)
		{
			rtm::vector_store3(scale, &frame_base()[track_index * QVVF_STRIDE + 7]);
		}

		RTM_FORCE_INLINE void RTM_SIMD_CALL write_float1(uint32_t track_index, rtm::scalarf_arg0 value)
		{
			rtm::scalar_store(value, &frame_base()[QVVF_STRIDE * m_num_transform_tracks + track_index]);
		}

	private:
		float* frame_base() const { return m_values + frame_stride() * m_frame; }
		uint32_t frame_stride() const { return QVVF_STRIDE * m_num_transform_tracks + m_num_scalar_tracks; }

		float* m_values;
		uint32_t m_num_transform_tracks;
		uint32_t m_num_scalar_tracks;
		uint32_t m_frame;
	};

	acl::ansi_allocator Allocator;
}

static thread_local char g_last_error[512];
static thread_local char g_last_info[512];


static void set_last_error(const char* message)
{
	if (message == nullptr)
		message = "unknown native exception";
	std::strncpy(g_last_error, message, sizeof(g_last_error) - 1);
	g_last_error[sizeof(g_last_error) - 1] = '\0';
}

// The scalar settings skip ACL's checks in initialize(), also database_context::contains(), which reads the header as a
// transform one. This is its bounds check with the HoYo header, without it seek() can read outside of the runtime headers.
static bool runtime_headers_hold(const database_context<hoyo_database_settings>& context, const compressed_database& database,
	const compressed_tracks& tracks)
{
	const acl_impl::tracks_database_header* tracks_db_header = tracks.get_version() == compressed_tracks_version16::vHoYo
		? acl_impl::get_hoyo_tracks_header(tracks).get_database_header()
		: acl_impl::get_transform_tracks_header(tracks).get_database_header();
	if (tracks_db_header == nullptr || !tracks_db_header->clip_header_offset.is_valid())
		return false;

	const uint32_t num_segments = tracks.get_version() == compressed_tracks_version16::vHoYo
		? acl_impl::get_hoyo_tracks_header(tracks).num_segments
		: acl_impl::get_transform_tracks_header(tracks).num_segments;

	const uint64_t headers_size = uint64_t(database.get_num_clips()) * sizeof(acl_impl::database_runtime_clip_header)
		+ uint64_t(database.get_num_segments()) * sizeof(acl_impl::database_runtime_segment_header);
	const uint64_t clip_end = uint64_t(uint32_t(tracks_db_header->clip_header_offset))
		+ sizeof(acl_impl::database_runtime_clip_header)
		+ uint64_t(num_segments) * sizeof(acl_impl::database_runtime_segment_header);
	if (clip_end > headers_size)
		return false;

	// The first member of the context is its acl_impl::database_context_v0, the HoYo decoder relies on it too.
	const acl_impl::database_context_v0* runtime = acl_impl::bit_cast<const acl_impl::database_context_v0*>(&context);
	return runtime->clip_segment_headers != nullptr;
}

// ACL trusts the size in the header, a truncated blob would be read past its buffer.
static compressed_tracks* parse_tracks(void* data, int size, const char* what)
{
	if (data == nullptr || size <= 0)
		return nullptr;

	if (size < 32) throw std::runtime_error("Truncated ACL header");
	error_result err;
	compressed_tracks* tracks = make_compressed_tracks(data, &err);
	if (!err.empty() || tracks == nullptr)
		throw std::runtime_error("Invalid ACL tracks");

	if (tracks->get_size() > static_cast<uint32_t>(size))
	{
		std::snprintf(g_last_error, sizeof(g_last_error),
			"%s blob declares %u bytes but only %d were provided", what, tracks->get_size(), size);
		return nullptr;
	}

	return tracks;
}

// The buffers are 16 byte aligned or null. bulk_data can be null with a database: GI has the bulk data right after the
// database blob.
static void decompress_zzz(void* transform_data, int transform_size, void* scalar_data, int scalar_size,
	void* database_data, int database_size, void* bulk_data, int bulk_size, zzzv2_decompressed_clip& out)
{
	out.values = nullptr;
	out.values_count = 0;
	out.times = nullptr;
	out.times_count = 0;

	compressed_tracks* transform_tracks = parse_tracks(transform_data, transform_size, "transform");
	compressed_tracks* scalar_tracks = parse_tracks(scalar_data, scalar_size, "scalar");

	if (transform_tracks == nullptr && scalar_tracks == nullptr)
		return;

	const compressed_database* database = nullptr;
	if (database_data != nullptr && database_size > 0)
	{
		if (database_size < 64) throw std::runtime_error("Truncated ACL database header");
		error_result err;
		database = make_compressed_database(database_data, &err);
		if (!err.empty())
			database = nullptr;
		else if (database != nullptr && database->get_size() > static_cast<uint32_t>(database_size))
		{
			std::snprintf(g_last_error, sizeof(g_last_error),
				"database declares %u bytes but only %d were provided", database->get_size(), database_size);
			database = nullptr;
		}
	}

	// the database context keeps references to the streamers, they have to live as long as the function
	const bool inline_bulk = database != nullptr && database->is_bulk_data_inline();
	const uint8_t* bulk = nullptr;
	uint32_t medium_size = 0;
	uint32_t low_size = 0;

	if (database != nullptr && !inline_bulk)
	{
		int available = bulk_size;
		bulk = static_cast<const uint8_t*>(bulk_data);
		if (bulk == nullptr || available <= 0)
		{
			bulk = add_offset_to_ptr<const uint8_t>(database_data, database->get_size());
			available = database_size - static_cast<int>(database->get_size());
		}

		medium_size = database->get_bulk_data_size(quality_tier::medium_importance);
		low_size = database->get_bulk_data_size(quality_tier::lowest_importance);

		// The header can ask for more bulk data than the clip has, streaming it would read past the buffer. Only what
		// is inline is decoded then.
		const uint64_t needed = static_cast<uint64_t>(align_to(medium_size, 4)) + low_size;
		if (available <= 0 || needed > static_cast<uint64_t>(available))
		{
			std::snprintf(g_last_error, sizeof(g_last_error),
				"database bulk needs %llu bytes (medium %u + low %u) but only %d are available; decoding without it",
				static_cast<unsigned long long>(needed), medium_size, low_size, available);
			bulk = nullptr;
			medium_size = 0;
			low_size = 0;
		}
	}

	// A stripped database with nothing to stream can't be used, the clip is decoded without it.
	const bool use_streamed_database = bulk != nullptr && (medium_size != 0 || low_size != 0);

	// null_database_streamer asserts on a null buffer even when the tier is empty. With two tiers, medium comes first.
	const uint8_t* safe_bulk = bulk != nullptr ? bulk : reinterpret_cast<const uint8_t*>(&medium_size);
	std::snprintf(g_last_info, sizeof(g_last_info),
		"inline=%d medium=%u low=%u dbSize=%u bulkGiven=%d tTracks=%u tSamples=%u tHasDb=%d sTracks=%u sSamples=%u sHasDb=%d",
		inline_bulk ? 1 : 0, medium_size, low_size,
		database != nullptr ? database->get_size() : 0u,
		bulk_data != nullptr ? 1 : 0,
		transform_tracks != nullptr ? transform_tracks->get_num_tracks() : 0u,
		transform_tracks != nullptr ? transform_tracks->get_num_samples_per_track() : 0u,
		transform_tracks != nullptr && transform_tracks->has_database() ? 1 : 0,
		scalar_tracks != nullptr ? scalar_tracks->get_num_tracks() : 0u,
		scalar_tracks != nullptr ? scalar_tracks->get_num_samples_per_track() : 0u,
		scalar_tracks != nullptr && scalar_tracks->has_database() ? 1 : 0);

	null_database_streamer medium_streamer(safe_bulk, medium_size);
	null_database_streamer low_streamer(medium_size != 0 ? safe_bulk + align_to(medium_size, 4) : safe_bulk, low_size);
	database_context<hoyo_database_settings> database_ctx;

	if (inline_bulk)
	{
		database_ctx.initialize(Allocator, *database);
	}
	else if (use_streamed_database)
	{
		database_ctx.initialize(Allocator, *database, medium_streamer, low_streamer);
		if (medium_size != 0)
			database_ctx.stream_in(quality_tier::medium_importance);
		if (low_size != 0)
			database_ctx.stream_in(quality_tier::lowest_importance);
	}

    if (((transform_tracks && transform_tracks->has_database()) ||
         (scalar_tracks && scalar_tracks->has_database())) && !database_ctx.is_initialized())
        throw std::runtime_error("Required ACL database could not be initialized");

	decompression_context<hoyo_transform_decompression_settings> transform_ctx;
	if (transform_tracks != nullptr)
	{
		if (transform_tracks->has_database() && database_ctx.is_initialized())
			transform_ctx.initialize(*transform_tracks, database_ctx);
		else
			transform_ctx.initialize(*transform_tracks);
	}

	decompression_context<hoyo_scalar_decompression_settings> scalar_ctx;
	if (scalar_tracks != nullptr)
	{
		if (scalar_tracks->has_database() && database_ctx.is_initialized())
		{
			if (runtime_headers_hold(database_ctx, *database, *scalar_tracks))
				scalar_ctx.initialize(*scalar_tracks, database_ctx);
			else
				set_last_error("scalar tracks point outside the database runtime headers; skipping the float curves");
		}
		else
			scalar_ctx.initialize(*scalar_tracks);
	}

	float step = 0.0f;
	uint32_t num_transform_tracks = 0;
	uint32_t num_scalar_tracks = 0;

	if (transform_ctx.is_initialized())
	{
		const uint32_t num_samples = transform_tracks->get_num_samples_per_track();
		num_transform_tracks = transform_tracks->get_num_tracks();
		out.times_count += static_cast<int>(num_samples);
		out.values_count += static_cast<int>(QVVF_STRIDE * num_samples * num_transform_tracks);
		step = rtm::scalar_reciprocal(transform_tracks->get_sample_rate());
	}

	// Scalar values keep their place even when they can't be decoded: the C# side finds a frame at
	// frameIndex * m_CurveCount, and m_CurveCount comes from the clip. They stay 0, only the float curves are lost.
	if (scalar_tracks != nullptr)
	{
		const uint32_t num_samples = scalar_tracks->get_num_samples_per_track();
		num_scalar_tracks = scalar_tracks->get_num_tracks();
		if (out.times_count == 0)
			out.times_count = static_cast<int>(num_samples);
		out.values_count += static_cast<int>(num_samples * num_scalar_tracks);
		if (step == 0.0f)
			step = rtm::scalar_reciprocal(scalar_tracks->get_sample_rate());
	}

	if (transform_tracks && scalar_tracks &&
        (transform_tracks->get_num_samples_per_track() != scalar_tracks->get_num_samples_per_track() ||
         transform_tracks->get_sample_rate() != scalar_tracks->get_sample_rate()))
        throw std::runtime_error("Transform and scalar sampling grids differ");

    if (out.times_count <= 0 || out.values_count <= 0)
	{
		out.times_count = 0;
		out.values_count = 0;
		return;
	}

	out.times = allocate_type_array<float>(Allocator, out.times_count);
	out.values = allocate_type_array<float>(Allocator, out.values_count);
	std::memset(out.values, 0, sizeof(float) * static_cast<size_t>(out.values_count));

	acl_writer writer(out.values, num_transform_tracks, num_scalar_tracks);

	for (int sample_index = 0; sample_index < out.times_count; ++sample_index)
		out.times[sample_index] = sample_index * step;

	// Two passes, so the transforms are kept when the decoder refuses a scalar track.
	if (transform_ctx.is_initialized())
	{
		try
		{
			for (int sample_index = 0; sample_index < out.times_count; ++sample_index)
			{
				writer.set_frame(static_cast<uint32_t>(sample_index));
				transform_ctx.seek(out.times[sample_index], sample_rounding_policy::none);
				transform_ctx.decompress_tracks(writer);
			}
		}
		catch (const std::exception& e)
		{
			set_last_error(e.what());
			std::strncat(g_last_error, " [transform pass]", sizeof(g_last_error) - std::strlen(g_last_error) - 1);
		}
	}

	if (scalar_ctx.is_initialized())
	{
		try
		{
			for (int sample_index = 0; sample_index < out.times_count; ++sample_index)
			{
				writer.set_frame(static_cast<uint32_t>(sample_index));
				scalar_ctx.seek(out.times[sample_index], sample_rounding_policy::none);
				scalar_ctx.decompress_tracks(writer);
			}
		}
		catch (const std::exception& e)
		{
			set_last_error(e.what());
			std::strncat(g_last_error, " [scalar pass]", sizeof(g_last_error) - std::strlen(g_last_error) - 1);
		}
	}
}

// What the checks above miss is an access violation, which C++ exceptions don't catch. MSVC builds catch it with SEH and
// give an empty clip, with the other compilers the program ends. What decompress_zzz had allocated is lost.
// __try needs a function without destructors.
#if defined(_MSC_VER) && !defined(__clang__)
static bool decompress_zzz_guarded(void* transform_data, int transform_size, void* scalar_data, int scalar_size,
	void* database_data, int database_size, void* bulk_data, int bulk_size, zzzv2_decompressed_clip& out)
{
	__try
	{
		decompress_zzz(transform_data, transform_size, scalar_data, scalar_size,
			database_data, database_size, bulk_data, bulk_size, out);
		return true;
	}
	__except (GetExceptionCode() == EXCEPTION_ACCESS_VIOLATION ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH)
	{
		return false;
	}
}
#else
static bool decompress_zzz_guarded(void* transform_data, int transform_size, void* scalar_data, int scalar_size,
	void* database_data, int database_size, void* bulk_data, int bulk_size, zzzv2_decompressed_clip& out)
{
	decompress_zzz(transform_data, transform_size, scalar_data, scalar_size,
		database_data, database_size, bulk_data, bulk_size, out);
	return true;
}
#endif

// ACL's checks throw (ACL_ON_ASSERT_THROW) instead of ending the program. An exception can't leave a C function, it
// becomes an empty clip and a message that the C# side logs.
AS_API(void) ZZZV2_DecompressTracks(void* transform_data, int transform_size, void* scalar_data, int scalar_size,
	void* database_data, int database_size, void* bulk_data, int bulk_size, zzzv2_decompressed_clip& out)
{
	out.values = nullptr;
	out.values_count = 0;
	out.times = nullptr;
	out.times_count = 0;

	g_last_error[0] = '\0';

	try
	{
		if (decompress_zzz_guarded(transform_data, transform_size, scalar_data, scalar_size,
			database_data, database_size, bulk_data, bulk_size, out))
			return;
		// The output can point at freed or half written buffers, so it isn't freed.
		set_last_error("native access violation while decoding; the clip data does not match what the decoder expects");
		out.values = nullptr;
		out.values_count = 0;
		out.times = nullptr;
		out.times_count = 0;
		return;
	}
	catch (const std::exception& e)
	{
		set_last_error(e.what());
	}
	catch (...)
	{
		set_last_error("unknown native exception");
	}

	if (out.times != nullptr)
		deallocate_type_array<float>(Allocator, out.times, out.times_count);
	if (out.values != nullptr)
		deallocate_type_array<float>(Allocator, out.values, out.values_count);

	out.values = nullptr;
	out.values_count = 0;
	out.times = nullptr;
	out.times_count = 0;
}

AS_API(const char*) ZZZV2_GetLastDecompressInfo()
{
	return g_last_info;
}

AS_API(const char*) ZZZV2_GetLastDecompressError()
{
	return g_last_error;
}

AS_API(void) ZZZV2_Dispose(zzzv2_decompressed_clip& out)
{
	deallocate_type_array<float>(Allocator, out.times, out.times_count);
	deallocate_type_array<float>(Allocator, out.values, out.values_count);
	out.values = nullptr;
	out.values_count = 0;
	out.times = nullptr;
	out.times_count = 0;
}
