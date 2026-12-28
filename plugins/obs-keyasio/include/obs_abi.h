#ifndef KEYASIO_OBS_ABI_H
#define KEYASIO_OBS_ABI_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>

#ifdef __cplusplus
extern "C" {
#endif

/* Compatible with OBS Studio 28, 29, 30, 31, 32+ (libobs rejects newer plugins only). */
#define OBS_LIBOBS_API_VER_28 (28u << 24)

#define MAX_AV_PLANES 8

#define LOG_ERROR   100
#define LOG_WARNING 200
#define LOG_INFO    300
#define LOG_DEBUG   400

#define OBS_SOURCE_AUDIO (1u << 1)

typedef struct obs_module obs_module_t;
typedef struct obs_source obs_source_t;
typedef struct obs_data obs_data_t;
typedef struct obs_properties obs_properties_t;
typedef struct obs_property obs_property_t;
typedef struct text_lookup text_lookup_t;
typedef struct gs_effect gs_effect_t;
typedef struct obs_source_frame obs_source_frame_t;
typedef struct obs_audio_data obs_audio_data_t;
typedef struct obs_source_audio_mix obs_source_audio_mix_t;
typedef struct audio_output_data audio_output_data_t;
typedef struct obs_mouse_event obs_mouse_event_t;
typedef struct obs_key_event obs_key_event_t;

typedef void (*obs_source_enum_proc_t)(obs_source_t *parent, obs_source_t *child, void *param);

enum obs_source_type {
	OBS_SOURCE_TYPE_INPUT = 0,
	OBS_SOURCE_TYPE_FILTER = 1,
	OBS_SOURCE_TYPE_TRANSITION = 2,
	OBS_SOURCE_TYPE_SCENE = 3,
};

enum obs_icon_type {
	OBS_ICON_TYPE_UNKNOWN = 0,
	OBS_ICON_TYPE_IMAGE = 1,
	OBS_ICON_TYPE_COLOR = 2,
	OBS_ICON_TYPE_SLIDESHOW = 3,
	OBS_ICON_TYPE_AUDIO_INPUT = 4,
	OBS_ICON_TYPE_AUDIO_OUTPUT = 5,
	OBS_ICON_TYPE_DESKTOP_CAPTURE = 6,
	OBS_ICON_TYPE_WINDOW_CAPTURE = 7,
	OBS_ICON_TYPE_GAME_CAPTURE = 8,
	OBS_ICON_TYPE_CAMERA = 9,
	OBS_ICON_TYPE_TEXT = 10,
	OBS_ICON_TYPE_MEDIA = 11,
	OBS_ICON_TYPE_BROWSER = 12,
	OBS_ICON_TYPE_CUSTOM = 13,
	OBS_ICON_TYPE_PROCESS_AUDIO_OUTPUT = 14,
};

enum audio_format {
	AUDIO_FORMAT_UNKNOWN = 0,
	AUDIO_FORMAT_U8BIT = 1,
	AUDIO_FORMAT_16BIT = 2,
	AUDIO_FORMAT_32BIT = 3,
	AUDIO_FORMAT_FLOAT = 4,
	AUDIO_FORMAT_U8BIT_PLANAR = 5,
	AUDIO_FORMAT_16BIT_PLANAR = 6,
	AUDIO_FORMAT_32BIT_PLANAR = 7,
	AUDIO_FORMAT_FLOAT_PLANAR = 8,
};

enum speaker_layout {
	SPEAKERS_UNKNOWN = 0,
	SPEAKERS_MONO = 1,
	SPEAKERS_STEREO = 2,
	SPEAKERS_2POINT1 = 3,
	SPEAKERS_4POINT0 = 4,
	SPEAKERS_4POINT1 = 5,
	SPEAKERS_5POINT1 = 6,
	SPEAKERS_7POINT1 = 8,
};

enum obs_combo_format {
	OBS_COMBO_FORMAT_INVALID = 0,
	OBS_COMBO_FORMAT_INT = 1,
	OBS_COMBO_FORMAT_FLOAT = 2,
	OBS_COMBO_FORMAT_STRING = 3,
	OBS_COMBO_FORMAT_BOOL = 4,
};

enum obs_combo_type {
	OBS_COMBO_TYPE_INVALID = 0,
	OBS_COMBO_TYPE_EDITABLE = 1,
	OBS_COMBO_TYPE_LIST = 2,
	OBS_COMBO_TYPE_RADIO = 3,
};

struct obs_source_audio {
	const uint8_t *data[MAX_AV_PLANES];
	uint32_t frames;
	enum speaker_layout speakers;
	enum audio_format format;
	uint32_t samples_per_sec;
	uint64_t timestamp;
};

/*
 * Matches libobs/obs-source.h struct obs_source_info through icon_type
 * (identical layout in OBS 28.0 through OBS 32.x; passed with sizeof() to
 * obs_register_source_s so newer libobs versions zero-initialize trailing fields).
 */
struct obs_source_info {
	const char *id;
	enum obs_source_type type;
	uint32_t output_flags;
	const char *(*get_name)(void *type_data);
	void *(*create)(obs_data_t *settings, obs_source_t *source);
	void (*destroy)(void *data);
	uint32_t (*get_width)(void *data);
	uint32_t (*get_height)(void *data);
	void (*get_defaults)(obs_data_t *settings);
	obs_properties_t *(*get_properties)(void *data);
	void (*update)(void *data, obs_data_t *settings);
	void (*activate)(void *data);
	void (*deactivate)(void *data);
	void (*show)(void *data);
	void (*hide)(void *data);
	void (*video_tick)(void *data, float seconds);
	void (*video_render)(void *data, gs_effect_t *effect);
	obs_source_frame_t *(*filter_video)(void *data, obs_source_frame_t *frame);
	obs_audio_data_t *(*filter_audio)(void *data, obs_audio_data_t *audio);
	void (*enum_active_sources)(void *data, obs_source_enum_proc_t enum_callback, void *param);
	void (*save)(void *data, obs_data_t *settings);
	void (*load)(void *data, obs_data_t *settings);
	void (*mouse_click)(void *data, const obs_mouse_event_t *event, int32_t type, bool mouse_up, uint32_t click_count);
	void (*mouse_move)(void *data, const obs_mouse_event_t *event, bool mouse_leave);
	void (*mouse_wheel)(void *data, const obs_mouse_event_t *event, int x_delta, int y_delta);
	void (*focus)(void *data, bool focus);
	void (*key_click)(void *data, const obs_key_event_t *event, bool key_up);
	void (*filter_remove)(void *data, obs_source_t *source);
	void *type_data;
	void (*free_type_data)(void *type_data);
	bool (*audio_render)(void *data, uint64_t *ts_out, obs_source_audio_mix_t *audio_output, uint32_t mixers, size_t channels, size_t sample_rate);
	void (*enum_all_sources)(void *data, obs_source_enum_proc_t enum_callback, void *param);
	void (*transition_start)(void *data);
	void (*transition_stop)(void *data);
	void (*get_defaults2)(void *type_data, obs_data_t *settings);
	obs_properties_t *(*get_properties2)(void *data, void *type_data);
	bool (*audio_mix)(void *data, uint64_t *ts_out, audio_output_data_t *audio_output, size_t channels, size_t sample_rate);
	enum obs_icon_type icon_type;
};

typedef struct ObsApi {
	void (*blog)(int log_level, const char *format, ...);
	void (*obs_register_source_s)(const struct obs_source_info *info, size_t size);
	void (*obs_source_output_audio)(obs_source_t *source, const struct obs_source_audio *audio);
	uint64_t (*os_gettime_ns)(void);
	obs_properties_t *(*obs_properties_create)(void);
	obs_property_t *(*obs_properties_add_list)(obs_properties_t *props, const char *name, const char *description, enum obs_combo_type type, enum obs_combo_format format);
	size_t (*obs_property_list_add_string)(obs_property_t *p, const char *name, const char *val);
	obs_property_t *(*obs_properties_add_bool)(obs_properties_t *props, const char *name, const char *description);
	void (*obs_data_set_default_string)(obs_data_t *data, const char *name, const char *val);
	const char *(*obs_data_get_string)(obs_data_t *data, const char *name);
	void (*obs_data_set_default_bool)(obs_data_t *data, const char *name, bool val);
	bool (*obs_data_get_bool)(obs_data_t *data, const char *name);
	text_lookup_t *(*obs_module_load_locale)(obs_module_t *module, const char *default_locale, const char *locale);
	bool (*text_lookup_getstr)(text_lookup_t *lookup, const char *lookup_val, const char **out);
	void (*text_lookup_destroy)(text_lookup_t *lookup);
	bool loaded;
} ObsApi;

#ifdef __cplusplus
}
#endif

#endif /* KEYASIO_OBS_ABI_H */
