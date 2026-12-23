#ifndef AS_AUDIO_H
#define AS_AUDIO_H

#include <stdint.h>

#if defined(_WIN32)
    #define AS_API __declspec(dllexport)
#else
    #define AS_API __attribute__((visibility("default")))
#endif

typedef struct {
    int channels;
    int sample_rate;
    int64_t samples;
    int loop_flag;
    int64_t loop_start;
    int64_t loop_end;
    int subsong_count;
    char codec[128];
    char format[128];
} as_info;

typedef struct as_stream as_stream;
typedef struct as_player as_player;

enum { AS_STOPPED = 0, AS_PLAYING = 1, AS_PAUSED = 2 };

/* Copies the data. Only the extension of the name matters (".fsb", ".ogg"...). */
AS_API as_stream* as_stream_open(const uint8_t* data, int64_t size, const char* name, int subsong);
AS_API void as_stream_get_info(as_stream* stream, as_info* info);
/* Interleaved 16-bit PCM. Returns the frames written, 0 at the end. */
AS_API int as_stream_read(as_stream* stream, int16_t* buffer, int frames);
AS_API void as_stream_seek(as_stream* stream, int64_t frame);
AS_API void as_stream_close(as_stream* stream);

/* Plays on the default output device. */
AS_API as_player* as_player_create(void);
AS_API int as_player_load(as_player* player, const uint8_t* data, int64_t size, const char* name);
AS_API void as_player_unload(as_player* player);
AS_API void as_player_get_info(as_player* player, as_info* info);
AS_API void as_player_play(as_player* player);
AS_API void as_player_pause(as_player* player);
AS_API void as_player_stop(as_player* player);
AS_API int as_player_get_state(as_player* player);
AS_API void as_player_seek(as_player* player, int64_t ms);
AS_API int64_t as_player_get_position(as_player* player);
AS_API int64_t as_player_get_length(as_player* player);
AS_API void as_player_set_loop(as_player* player, int loop);
AS_API void as_player_set_volume(as_player* player, float volume);
AS_API void as_player_destroy(as_player* player);

AS_API const char* as_get_last_error(void);

#endif
