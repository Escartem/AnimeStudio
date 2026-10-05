#include <stdlib.h>
#include <string.h>
#include <stdio.h>

#include "as_audio.h"
#include "libvgmstream.h"
#include "miniaudio.h"

#if defined(_WIN32)
    #define THREAD_LOCAL __declspec(thread)
#else
    #define THREAD_LOCAL __thread
#endif

static THREAD_LOCAL char last_error[256];

static void set_error(const char* message) {
    snprintf(last_error, sizeof(last_error), "%s", message);
}

AS_API const char* as_get_last_error(void) {
    return last_error;
}

/* memory streamfile */

typedef struct {
    const uint8_t* data;   /* owned by the as_stream */
    int64_t size;
    char name[260];
} memory_file;

static int mf_read(void* user_data, uint8_t* dst, int64_t offset, int length) {
    memory_file* mf = user_data;
    if (offset < 0 || offset >= mf->size || length <= 0)
        return 0;
    if (length > mf->size - offset)
        length = (int)(mf->size - offset);
    memcpy(dst, mf->data + offset, length);
    return length;
}

static int64_t mf_get_size(void* user_data) {
    return ((memory_file*)user_data)->size;
}

static const char* mf_get_name(void* user_data) {
    return ((memory_file*)user_data)->name;
}

static libstreamfile_t* mf_create(const uint8_t* data, int64_t size, const char* name);

/* There are no companion files in memory. */
static libstreamfile_t* mf_open(void* user_data, const char* filename) {
    memory_file* mf = user_data;
    if (!filename || strcmp(filename, mf->name) != 0)
        return NULL;
    return mf_create(mf->data, mf->size, mf->name);
}

static void mf_close(libstreamfile_t* libsf) {
    if (!libsf)
        return;
    free(libsf->user_data);
    free(libsf);
}

static libstreamfile_t* mf_create(const uint8_t* data, int64_t size, const char* name) {
    libstreamfile_t* libsf = calloc(1, sizeof(libstreamfile_t));
    memory_file* mf = calloc(1, sizeof(memory_file));
    if (!libsf || !mf) {
        free(libsf);
        free(mf);
        return NULL;
    }
    mf->data = data;
    mf->size = size;
    snprintf(mf->name, sizeof(mf->name), "%s", name && name[0] ? name : "audio.fsb");
    libsf->user_data = mf;
    libsf->read = mf_read;
    libsf->get_size = mf_get_size;
    libsf->get_name = mf_get_name;
    libsf->open = mf_open;
    libsf->close = mf_close;
    return libsf;
}

/* ---- decoder ---- */

struct as_stream {
    uint8_t* data;
    int64_t size;
    libvgmstream_t* lib;
};

AS_API as_stream* as_stream_open(const uint8_t* data, int64_t size, const char* name, int subsong) {
    if (!data || size <= 0) {
        set_error("empty data");
        return NULL;
    }
    as_stream* stream = calloc(1, sizeof(as_stream));
    if (!stream)
        return NULL;
    stream->data = malloc((size_t)size);
    if (!stream->data) {
        free(stream);
        set_error("out of memory");
        return NULL;
    }
    memcpy(stream->data, data, (size_t)size);
    stream->size = size;

    libvgmstream_config_t cfg = {0};
    cfg.ignore_loop = true;
    cfg.force_sfmt = LIBVGMSTREAM_SFMT_PCM16;

    libstreamfile_t* libsf = mf_create(stream->data, size, name);
    stream->lib = libsf ? libvgmstream_create(libsf, subsong, &cfg) : NULL;
    libstreamfile_close(libsf);
    if (!stream->lib) {
        set_error("format not supported by vgmstream");
        free(stream->data);
        free(stream);
        return NULL;
    }
    return stream;
}

AS_API void as_stream_get_info(as_stream* stream, as_info* info) {
    memset(info, 0, sizeof(*info));
    if (!stream)
        return;
    const libvgmstream_format_t* format = stream->lib->format;
    info->channels = format->channels;
    info->sample_rate = format->sample_rate;
    info->samples = format->play_samples;
    info->loop_flag = format->loop_flag;
    info->loop_start = format->loop_start;
    info->loop_end = format->loop_end;
    info->subsong_count = format->subsong_count;
    snprintf(info->codec, sizeof(info->codec), "%s", format->codec_name);
    snprintf(info->format, sizeof(info->format), "%s", format->meta_name);
}

AS_API int as_stream_read(as_stream* stream, int16_t* buffer, int frames) {
    if (!stream || frames <= 0)
        return 0;
    if (stream->lib->decoder->done)
        return 0;
    if (libvgmstream_fill(stream->lib, buffer, frames) < 0)
        return 0;
    return stream->lib->decoder->buf_samples;
}

AS_API void as_stream_seek(as_stream* stream, int64_t frame) {
    if (!stream)
        return;
    if (frame <= 0)
        libvgmstream_reset(stream->lib);
    else
        libvgmstream_seek(stream->lib, frame);
}

AS_API void as_stream_close(as_stream* stream) {
    if (!stream)
        return;
    libvgmstream_free(stream->lib);
    free(stream->data);
    free(stream);
}

/* ---- player ---- */

struct as_player {
    ma_device device;
    int device_ready;
    ma_mutex lock;
    as_stream* stream;
    as_info info;
    volatile int state;
    volatile int loop;
    float volume;
    volatile int64_t position;   /* frames played */
};

/* Audio thread. Stopped and paused players keep the device open and output silence. */
static void data_callback(ma_device* device, void* output, const void* input, ma_uint32 frame_count) {
    (void)input;
    as_player* player = device->pUserData;
    int16_t* out = output;
    int channels = player->info.channels;
    ma_uint32 written = 0;

    ma_mutex_lock(&player->lock);
    while (player->state == AS_PLAYING && player->stream && written < frame_count) {
        int got = as_stream_read(player->stream, out + (size_t)written * channels, (int)(frame_count - written));
        if (got > 0) {
            written += got;
            player->position += got;
            continue;
        }
        as_stream_seek(player->stream, 0);
        player->position = 0;
        if (!player->loop)
            player->state = AS_STOPPED;
    }
    ma_mutex_unlock(&player->lock);

    if (written < frame_count)
        memset(out + (size_t)written * channels, 0, (size_t)(frame_count - written) * channels * sizeof(int16_t));
}

AS_API as_player* as_player_create(void) {
    as_player* player = calloc(1, sizeof(as_player));
    if (!player)
        return NULL;
    player->volume = 1.0f;
    if (ma_mutex_init(&player->lock) != MA_SUCCESS) {
        free(player);
        return NULL;
    }
    return player;
}

AS_API void as_player_unload(as_player* player) {
    if (!player)
        return;
    if (player->device_ready) {
        ma_device_uninit(&player->device);
        player->device_ready = 0;
    }
    ma_mutex_lock(&player->lock);
    as_stream_close(player->stream);
    player->stream = NULL;
    player->state = AS_STOPPED;
    player->position = 0;
    memset(&player->info, 0, sizeof(player->info));
    ma_mutex_unlock(&player->lock);
}

AS_API int as_player_load(as_player* player, const uint8_t* data, int64_t size, const char* name) {
    if (!player)
        return 0;
    as_player_unload(player);

    as_stream* stream = as_stream_open(data, size, name, 0);
    if (!stream)
        return 0;

    as_info info;
    as_stream_get_info(stream, &info);

    ma_device_config config = ma_device_config_init(ma_device_type_playback);
    config.playback.format = ma_format_s16;
    config.playback.channels = info.channels;
    config.sampleRate = info.sample_rate;
    config.dataCallback = data_callback;
    config.pUserData = player;

    ma_mutex_lock(&player->lock);
    player->stream = stream;
    player->info = info;
    player->state = AS_STOPPED;
    player->position = 0;
    ma_mutex_unlock(&player->lock);

    if (ma_device_init(NULL, &config, &player->device) != MA_SUCCESS) {
        set_error("unable to open the audio output device");
        as_player_unload(player);
        return 0;
    }
    player->device_ready = 1;
    ma_device_set_master_volume(&player->device, player->volume);
    if (ma_device_start(&player->device) != MA_SUCCESS) {
        set_error("unable to start the audio output device");
        as_player_unload(player);
        return 0;
    }
    return 1;
}

AS_API void as_player_get_info(as_player* player, as_info* info) {
    if (player)
        *info = player->info;
    else
        memset(info, 0, sizeof(*info));
}

AS_API void as_player_play(as_player* player) {
    if (player && player->stream)
        player->state = AS_PLAYING;
}

AS_API void as_player_pause(as_player* player) {
    if (!player || !player->stream)
        return;
    if (player->state == AS_PLAYING)
        player->state = AS_PAUSED;
    else if (player->state == AS_PAUSED)
        player->state = AS_PLAYING;
}

AS_API void as_player_stop(as_player* player) {
    if (!player || !player->stream)
        return;
    ma_mutex_lock(&player->lock);
    player->state = AS_STOPPED;
    as_stream_seek(player->stream, 0);
    player->position = 0;
    ma_mutex_unlock(&player->lock);
}

AS_API int as_player_get_state(as_player* player) {
    return player ? player->state : AS_STOPPED;
}

AS_API void as_player_seek(as_player* player, int64_t ms) {
    if (!player || !player->stream || player->info.sample_rate <= 0)
        return;
    int64_t frame = ms * player->info.sample_rate / 1000;
    if (frame < 0)
        frame = 0;
    if (frame > player->info.samples)
        frame = player->info.samples;
    ma_mutex_lock(&player->lock);
    as_stream_seek(player->stream, frame);
    player->position = frame;
    ma_mutex_unlock(&player->lock);
}

AS_API int64_t as_player_get_position(as_player* player) {
    if (!player || player->info.sample_rate <= 0)
        return 0;
    return player->position * 1000 / player->info.sample_rate;
}

AS_API int64_t as_player_get_length(as_player* player) {
    if (!player || player->info.sample_rate <= 0)
        return 0;
    return player->info.samples * 1000 / player->info.sample_rate;
}

AS_API void as_player_set_loop(as_player* player, int loop) {
    if (player)
        player->loop = loop;
}

AS_API void as_player_set_volume(as_player* player, float volume) {
    if (!player)
        return;
    player->volume = volume;
    if (player->device_ready)
        ma_device_set_master_volume(&player->device, volume);
}

AS_API void as_player_destroy(as_player* player) {
    if (!player)
        return;
    as_player_unload(player);
    ma_mutex_uninit(&player->lock);
    free(player);
}
