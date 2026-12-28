#include "keyasio_shm.h"
#include "obs_abi.h"

#include <stdlib.h>
#include <string.h>

#ifndef CREATE_WAITABLE_TIMER_HIGH_RESOLUTION
#define CREATE_WAITABLE_TIMER_HIGH_RESOLUTION 0x00000002
#endif

#define KEYASIO_SOURCE_ID        "keyasio_audio_capture"
#define KEYASIO_SETTING_CHANNEL  "channel"
#define KEYASIO_CHANNEL_MASTER   0
#define KEYASIO_CHANNEL_EFFECTS  1
#define KEYASIO_CHANNEL_MUSIC    2

#define KEYASIO_MAX_CHANNELS     8u
#define KEYASIO_CHUNK_FRAMES     2048u
#define KEYASIO_STALE_TIMEOUT_MS 250ULL
#define KEYASIO_DRIFT_RESET_NS   50000000ULL /* 50 ms */

static obs_module_t *g_module = NULL;
static text_lookup_t *g_locale = NULL;
static ObsApi g_obs = {0};

#define LOAD_SYM(mod, name) \
	do { \
		FARPROC sym_ = GetProcAddress((mod), #name); \
		if (!sym_) return false; \
		memcpy(&g_obs.name, &sym_, sizeof(sym_)); \
	} while (0)

static bool obs_api_ensure_loaded(void)
{
	if (g_obs.loaded)
		return true;

	HMODULE obs_mod = GetModuleHandleW(L"obs.dll");
	if (!obs_mod)
		return false;

	LOAD_SYM(obs_mod, blog);
	LOAD_SYM(obs_mod, obs_register_source_s);
	LOAD_SYM(obs_mod, obs_source_output_audio);
	LOAD_SYM(obs_mod, os_gettime_ns);
	LOAD_SYM(obs_mod, obs_properties_create);
	LOAD_SYM(obs_mod, obs_properties_add_list);
	LOAD_SYM(obs_mod, obs_property_list_add_string);
	LOAD_SYM(obs_mod, obs_properties_add_bool);
	LOAD_SYM(obs_mod, obs_data_set_default_string);
	LOAD_SYM(obs_mod, obs_data_get_string);
	LOAD_SYM(obs_mod, obs_data_set_default_bool);
	LOAD_SYM(obs_mod, obs_data_get_bool);
	LOAD_SYM(obs_mod, obs_module_load_locale);
	LOAD_SYM(obs_mod, text_lookup_getstr);
	LOAD_SYM(obs_mod, text_lookup_destroy);

	g_obs.loaded = true;
	return true;
}

static const char *loc(const char *key, const char *fallback)
{
	if (g_locale && g_obs.text_lookup_getstr) {
		const char *out = NULL;
		if (g_obs.text_lookup_getstr(g_locale, key, &out) && out && out[0] != '\0')
			return out;
	}
	return fallback;
}

static int parse_channel(const char *channel_str)
{
	if (!channel_str)
		return KEYASIO_CHANNEL_MASTER;
	if (strcmp(channel_str, "effects") == 0)
		return KEYASIO_CHANNEL_EFFECTS;
	if (strcmp(channel_str, "music") == 0)
		return KEYASIO_CHANNEL_MUSIC;
	return KEYASIO_CHANNEL_MASTER;
}

static const wchar_t *channel_map_name(int channel)
{
	switch (channel) {
	case KEYASIO_CHANNEL_EFFECTS:
		return KEYASIO_SHM_NAME_EFFECTS;
	case KEYASIO_CHANNEL_MUSIC:
		return KEYASIO_SHM_NAME_MUSIC;
	default:
		return KEYASIO_SHM_NAME_MASTER;
	}
}

static enum speaker_layout channels_to_speakers(uint32_t channels)
{
	switch (channels) {
	case 1:
		return SPEAKERS_MONO;
	case 2:
		return SPEAKERS_STEREO;
	case 3:
		return SPEAKERS_2POINT1;
	case 4:
		return SPEAKERS_4POINT0;
	case 5:
		return SPEAKERS_4POINT1;
	case 6:
		return SPEAKERS_5POINT1;
	case 8:
		return SPEAKERS_7POINT1;
	default:
		return SPEAKERS_UNKNOWN;
	}
}

static bool is_power_of_two(uint32_t x)
{
	return x != 0 && (x & (x - 1u)) == 0;
}

static uint64_t read_u64_acquire(const volatile uint64_t *ptr)
{
	uint64_t val = *ptr;
	MemoryBarrier();
	return val;
}

static uint32_t read_u32_acquire(const volatile uint32_t *ptr)
{
	uint32_t val = *ptr;
	MemoryBarrier();
	return val;
}

typedef struct ShmSnapshot {
	uint32_t format_seq;
	uint32_t sample_rate;
	uint32_t channels;
	uint32_t capacity_frames;
	uint32_t flags;
	uint64_t write_frame_index;
	uint64_t last_write_qpc;
	uint64_t qpc_frequency;
	uint64_t session_id;
} ShmSnapshot;

static bool read_header_snapshot(const KeyAsioShmHeader *hdr, ShmSnapshot *out)
{
	const volatile KeyAsioShmHeader *vh = (const volatile KeyAsioShmHeader *)hdr;

	for (int attempt = 0; attempt < 8; ++attempt) {
		uint32_t seq1 = read_u32_acquire(&vh->format_seq);
		if ((seq1 & 1u) != 0)
			continue;

		uint32_t magic = vh->magic;
		uint32_t version = vh->version;
		uint32_t sample_rate = vh->sample_rate;
		uint32_t channels = vh->channels;
		uint32_t capacity_frames = vh->capacity_frames;
		uint32_t flags = vh->flags;
		uint64_t write_idx = read_u64_acquire(&vh->write_frame_index);
		uint64_t last_qpc = vh->last_write_qpc;
		uint64_t qpc_freq = vh->qpc_frequency;
		uint64_t session_id = vh->session_id;

		MemoryBarrier();
		uint32_t seq2 = vh->format_seq;
		if (seq1 != seq2)
			continue;

		if (magic != KEYASIO_SHM_MAGIC || version != KEYASIO_SHM_VERSION)
			return false;
		if (sample_rate == 0 || channels == 0 || channels > KEYASIO_MAX_CHANNELS)
			return false;
		if (!is_power_of_two(capacity_frames))
			return false;
		if ((uint64_t)capacity_frames * (uint64_t)channels > KEYASIO_SHM_DATA_FLOATS)
			return false;

		out->format_seq = seq2;
		out->sample_rate = sample_rate;
		out->channels = channels;
		out->capacity_frames = capacity_frames;
		out->flags = flags;
		out->write_frame_index = write_idx;
		out->last_write_qpc = last_qpc;
		out->qpc_frequency = qpc_freq;
		out->session_id = session_id;
		return true;
	}

	return false;
}

typedef struct KeyAsioSourceContext {
	obs_source_t *source;
	volatile LONG desired_channel;
	HANDLE stop_event;
	HANDLE wake_event;
	HANDLE thread;
} KeyAsioSourceContext;

static void close_mapping(HANDLE *h_map, void **view)
{
	if (*view) {
		UnmapViewOfFile(*view);
		*view = NULL;
	}
	if (*h_map) {
		CloseHandle(*h_map);
		*h_map = NULL;
	}
}

static bool open_mapping(int channel, HANDLE *h_map, void **view)
{
	close_mapping(h_map, view);

	HANDLE map = OpenFileMappingW(FILE_MAP_READ, FALSE, channel_map_name(channel));
	if (!map)
		return false;

	void *ptr = MapViewOfFile(map, FILE_MAP_READ, 0, 0, KEYASIO_SHM_TOTAL_BYTES);
	if (!ptr) {
		CloseHandle(map);
		return false;
	}

	*h_map = map;
	*view = ptr;
	return true;
}

static void wait_interval(KeyAsioSourceContext *ctx, HANDLE timer, DWORD fallback_ms, LONGLONG timer_100ns)
{
	if (timer) {
		LARGE_INTEGER due;
		due.QuadPart = -timer_100ns;
		if (SetWaitableTimer(timer, &due, 0, NULL, NULL, FALSE)) {
			HANDLE handles[3] = {ctx->stop_event, ctx->wake_event, timer};
			WaitForMultipleObjects(3, handles, FALSE, INFINITE);
			return;
		}
	}

	HANDLE handles[2] = {ctx->stop_event, ctx->wake_event};
	WaitForMultipleObjects(2, handles, FALSE, fallback_ms);
}

static DWORD WINAPI capture_thread_proc(LPVOID param)
{
	KeyAsioSourceContext *ctx = (KeyAsioSourceContext *)param;
	float *scratch = (float *)malloc((size_t)KEYASIO_CHUNK_FRAMES * KEYASIO_MAX_CHANNELS * sizeof(float));
	if (!scratch) {
		if (g_obs.blog)
			g_obs.blog(LOG_ERROR, "[obs-keyasio] Failed to allocate scratch buffer");
		return 1;
	}

	HANDLE timer = CreateWaitableTimerExW(NULL, NULL, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
	HANDLE h_map = NULL;
	void *view = NULL;

	int current_channel = -1;
	bool has_sync = false;
	bool ts_initialized = false;
	uint64_t last_session_id = 0;
	uint32_t last_format_seq = 0;
	uint64_t local_read_frame = 0;
	uint64_t next_ts_ns = 0;

	LARGE_INTEGER local_qpc_freq;
	QueryPerformanceFrequency(&local_qpc_freq);

	while (WaitForSingleObject(ctx->stop_event, 0) == WAIT_TIMEOUT) {
		int desired = (int)InterlockedCompareExchange(&ctx->desired_channel, 0, 0);
		if (desired != current_channel) {
			close_mapping(&h_map, &view);
			current_channel = desired;
			has_sync = false;
			ts_initialized = false;
			ResetEvent(ctx->wake_event);
		}

		if (!view) {
			if (!open_mapping(current_channel, &h_map, &view)) {
				wait_interval(ctx, timer, 100, 1000000LL); /* 100 ms */
				continue;
			}
			has_sync = false;
			ts_initialized = false;
		}

		const KeyAsioShmHeader *hdr = (const KeyAsioShmHeader *)view;
		ShmSnapshot snap;
		if (!read_header_snapshot(hdr, &snap)) {
			has_sync = false;
			ts_initialized = false;
			wait_interval(ctx, timer, 50, 500000LL); /* 50 ms */
			continue;
		}

		if ((snap.flags & KEYASIO_SHM_FLAG_ACTIVE) == 0) {
			has_sync = false;
			ts_initialized = false;
			wait_interval(ctx, timer, 50, 500000LL); /* 50 ms */
			continue;
		}

		uint64_t freq = snap.qpc_frequency != 0 ? snap.qpc_frequency : (uint64_t)local_qpc_freq.QuadPart;
		if (freq != 0) {
			LARGE_INTEGER now_qpc;
			QueryPerformanceCounter(&now_qpc);
			uint64_t now_u = (uint64_t)now_qpc.QuadPart;
			if (now_u > snap.last_write_qpc) {
				uint64_t elapsed_ms = ((now_u - snap.last_write_qpc) * 1000ULL) / freq;
				if (elapsed_ms > KEYASIO_STALE_TIMEOUT_MS) {
					has_sync = false;
					ts_initialized = false;
					wait_interval(ctx, timer, 50, 500000LL); /* 50 ms */
					continue;
				}
			}
		}

		if (!has_sync || snap.session_id != last_session_id || snap.format_seq != last_format_seq) {
			last_session_id = snap.session_id;
			last_format_seq = snap.format_seq;
			local_read_frame = snap.write_frame_index;
			has_sync = true;
			ts_initialized = false;
			wait_interval(ctx, timer, 2, 20000LL); /* 2 ms */
			continue;
		}

		if (snap.write_frame_index < local_read_frame) {
			/* Writer reset index without changing session_id; resync cleanly. */
			local_read_frame = snap.write_frame_index;
			ts_initialized = false;
			wait_interval(ctx, timer, 2, 20000LL);
			continue;
		}

		uint64_t available = snap.write_frame_index - local_read_frame;
		if (available == 0) {
			wait_interval(ctx, timer, 2, 20000LL); /* 2 ms */
			continue;
		}

		uint64_t max_lag = snap.capacity_frames > 512u ? (uint64_t)(snap.capacity_frames - 512u) : (uint64_t)(snap.capacity_frames / 2u);
		if (available > max_lag) {
			local_read_frame = snap.write_frame_index;
			ts_initialized = false;
			wait_interval(ctx, timer, 2, 20000LL);
			continue;
		}

		const float *ring_data = (const float *)((const uint8_t *)view + KEYASIO_SHM_HEADER_BYTES);
		uint32_t mask = snap.capacity_frames - 1u;
		uint32_t channels = snap.channels;
		enum speaker_layout speakers = channels_to_speakers(channels);

		while (available > 0 && WaitForSingleObject(ctx->stop_event, 0) == WAIT_TIMEOUT) {
			uint32_t frames = available > KEYASIO_CHUNK_FRAMES ? KEYASIO_CHUNK_FRAMES : (uint32_t)available;
			uint32_t start_frame = (uint32_t)(local_read_frame & mask);
			uint32_t first_frames = snap.capacity_frames - start_frame;
			if (first_frames > frames)
				first_frames = frames;
			uint32_t second_frames = frames - first_frames;

			size_t first_floats = (size_t)first_frames * channels;
			memcpy(scratch, ring_data + (size_t)start_frame * channels, first_floats * sizeof(float));
			if (second_frames > 0) {
				size_t second_floats = (size_t)second_frames * channels;
				memcpy(scratch + first_floats, ring_data, second_floats * sizeof(float));
			}

			/* Verify the writer did not change format or overwrite our slot mid-copy. */
			ShmSnapshot post;
			if (!read_header_snapshot(hdr, &post) ||
			    post.session_id != last_session_id ||
			    post.format_seq != last_format_seq ||
			    (post.write_frame_index - local_read_frame) > snap.capacity_frames) {
				has_sync = false;
				ts_initialized = false;
				break;
			}

			uint64_t chunk_ns = ((uint64_t)frames * 1000000000ULL) / snap.sample_rate;
			uint64_t now_ns = g_obs.os_gettime_ns();
			uint64_t anchor_ns = now_ns > chunk_ns ? (now_ns - chunk_ns) : now_ns;

			if (!ts_initialized) {
				next_ts_ns = anchor_ns;
				ts_initialized = true;
			} else {
				uint64_t drift = next_ts_ns > anchor_ns ? (next_ts_ns - anchor_ns) : (anchor_ns - next_ts_ns);
				if (drift > KEYASIO_DRIFT_RESET_NS) {
					next_ts_ns = anchor_ns;
				}
			}

			struct obs_source_audio audio = {0};
			audio.data[0] = (const uint8_t *)scratch;
			audio.frames = frames;
			audio.speakers = speakers;
			audio.format = AUDIO_FORMAT_FLOAT;
			audio.samples_per_sec = snap.sample_rate;
			audio.timestamp = next_ts_ns;

			g_obs.obs_source_output_audio(ctx->source, &audio);

			next_ts_ns += chunk_ns;
			local_read_frame += frames;
			available -= frames;
		}

		wait_interval(ctx, timer, 2, 20000LL);
	}

	close_mapping(&h_map, &view);
	if (timer)
		CloseHandle(timer);
	free(scratch);
	return 0;
}

static const char *keyasio_get_name(void *type_data)
{
	(void)type_data;
	return loc("KeyAsioAudioCapture", "KeyASIO Audio Capture");
}

static void keyasio_get_defaults(obs_data_t *settings)
{
	g_obs.obs_data_set_default_string(settings, KEYASIO_SETTING_CHANNEL, "master");
}

static obs_properties_t *keyasio_get_properties(void *data)
{
	(void)data;
	obs_properties_t *props = g_obs.obs_properties_create();
	obs_property_t *list = g_obs.obs_properties_add_list(
		props,
		KEYASIO_SETTING_CHANNEL,
		loc("Channel", "Audio Channel"),
		OBS_COMBO_TYPE_LIST,
		OBS_COMBO_FORMAT_STRING);

	g_obs.obs_property_list_add_string(list, loc("Channel.Master", "Master (Mix)"), "master");
	g_obs.obs_property_list_add_string(list, loc("Channel.Effects", "Effects (Hitsounds)"), "effects");
	g_obs.obs_property_list_add_string(list, loc("Channel.Music", "Music"), "music");
	return props;
}

static void keyasio_update(void *data, obs_data_t *settings)
{
	KeyAsioSourceContext *ctx = (KeyAsioSourceContext *)data;
	const char *channel_str = g_obs.obs_data_get_string(settings, KEYASIO_SETTING_CHANNEL);
	int channel = parse_channel(channel_str);
	InterlockedExchange(&ctx->desired_channel, (LONG)channel);
	if (ctx->wake_event)
		SetEvent(ctx->wake_event);
}

static void *keyasio_create(obs_data_t *settings, obs_source_t *source)
{
	KeyAsioSourceContext *ctx = (KeyAsioSourceContext *)calloc(1, sizeof(KeyAsioSourceContext));
	if (!ctx)
		return NULL;

	ctx->source = source;
	ctx->desired_channel = (LONG)parse_channel(g_obs.obs_data_get_string(settings, KEYASIO_SETTING_CHANNEL));
	ctx->stop_event = CreateEventW(NULL, TRUE, FALSE, NULL);
	ctx->wake_event = CreateEventW(NULL, FALSE, FALSE, NULL);
	if (!ctx->stop_event || !ctx->wake_event) {
		if (ctx->stop_event) CloseHandle(ctx->stop_event);
		if (ctx->wake_event) CloseHandle(ctx->wake_event);
		free(ctx);
		return NULL;
	}

	ctx->thread = CreateThread(NULL, 0, capture_thread_proc, ctx, 0, NULL);
	if (!ctx->thread) {
		CloseHandle(ctx->stop_event);
		CloseHandle(ctx->wake_event);
		free(ctx);
		return NULL;
	}

	return ctx;
}

static void keyasio_destroy(void *data)
{
	KeyAsioSourceContext *ctx = (KeyAsioSourceContext *)data;
	if (!ctx)
		return;

	if (ctx->stop_event)
		SetEvent(ctx->stop_event);
	if (ctx->wake_event)
		SetEvent(ctx->wake_event);
	if (ctx->thread) {
		WaitForSingleObject(ctx->thread, INFINITE);
		CloseHandle(ctx->thread);
	}
	if (ctx->stop_event)
		CloseHandle(ctx->stop_event);
	if (ctx->wake_event)
		CloseHandle(ctx->wake_event);
	free(ctx);
}

/* Required OBS module exports */
__declspec(dllexport) void obs_module_set_pointer(obs_module_t *module)
{
	g_module = module;
}

__declspec(dllexport) uint32_t obs_module_ver(void)
{
	return OBS_LIBOBS_API_VER_28;
}

__declspec(dllexport) const char *obs_module_name(void)
{
	return "KeyASIO Audio Capture";
}

__declspec(dllexport) const char *obs_module_description(void)
{
	return "Low-latency shared-memory audio capture source for KeyASIO.";
}

__declspec(dllexport) const char *obs_module_author(void)
{
	return "Milkitic / KeyASIO";
}

__declspec(dllexport) void obs_module_set_locale(const char *locale)
{
	if (!obs_api_ensure_loaded() || !g_module)
		return;

	if (g_locale) {
		g_obs.text_lookup_destroy(g_locale);
		g_locale = NULL;
	}

	g_locale = g_obs.obs_module_load_locale(g_module, "en-US", locale);
}

__declspec(dllexport) void obs_module_free_locale(void)
{
	if (g_locale && g_obs.text_lookup_destroy) {
		g_obs.text_lookup_destroy(g_locale);
		g_locale = NULL;
	}
}

__declspec(dllexport) bool obs_module_load(void)
{
	if (!obs_api_ensure_loaded())
		return false;

	struct obs_source_info info = {0};
	info.id = KEYASIO_SOURCE_ID;
	info.type = OBS_SOURCE_TYPE_INPUT;
	info.output_flags = OBS_SOURCE_AUDIO;
	info.get_name = keyasio_get_name;
	info.create = keyasio_create;
	info.destroy = keyasio_destroy;
	info.get_defaults = keyasio_get_defaults;
	info.get_properties = keyasio_get_properties;
	info.update = keyasio_update;
	info.icon_type = OBS_ICON_TYPE_AUDIO_OUTPUT;

	g_obs.obs_register_source_s(&info, sizeof(info));
	g_obs.blog(LOG_INFO, "[obs-keyasio] Loaded KeyASIO Audio Capture plugin (protocol v%u)", KEYASIO_SHM_VERSION);
	return true;
}

__declspec(dllexport) void obs_module_unload(void)
{
	if (g_obs.blog)
		g_obs.blog(LOG_INFO, "[obs-keyasio] Unloaded KeyASIO Audio Capture plugin");
}
