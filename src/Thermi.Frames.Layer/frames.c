// Counting and sending a process's presents for thermi's layer (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md): what
// runs on a present, the connection to the service and whom it trusts, and where the layer stays out.

#define _GNU_SOURCE
#include <dlfcn.h>
#include <errno.h>
#include <limits.h>
#include <pthread.h>
#include <stdatomic.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/un.h>
#include <time.h>
#include <unistd.h>

#include "frames.h"

// The message's shape, which the service's FramesSocket reads: a magic, a version, a count and that many times, in
// nanoseconds on CLOCK_MONOTONIC, in the machine's own byte order, as both ends run on it.
#define MESSAGE_MAGIC 0x52464854u
#define MESSAGE_VERSION 1u
#define BATCH 512
#define SECOND_NS 1000000000ll
#define SEND_EVERY_NS (SECOND_NS / 10)
#define CONNECT_EVERY_NS (2 * SECOND_NS)
#define DEFAULT_SOCKET "thermi-frames"

// The frames a second a process presents before it connects, spec 005's steady rate: a window that redraws now and then
// never holds one of the service's connections.
#define STEADY_FRAMES 10

// The file beside the library that the package gives to the service's user, whom the layer trusts with its frames.
#define OWNER_FILE "thermi-frames.owner"

// What the kernel shows for a user its namespace does not map, as the service's user seen from inside Steam's container.
#define OVERFLOW_UID 65534u

// Steam's app ids of the games found to refuse a layer they did not ship. None is known to: each one found goes here with
// the game's name and the report that found it.
static const char *const refused_games[] = {NULL};

// Programs whose presents are a desktop's, not an app's, as dwm.exe's are on Windows.
static const char *const compositors[] = {"gamescope", NULL};

struct message {
    uint32_t magic;
    uint16_t version;
    uint16_t count;
    uint64_t times[BATCH];
};

static pthread_once_t decided = PTHREAD_ONCE_INIT;
static atomic_bool counting;
static char layer_folder[PATH_MAX];

// The batch, its connection and its clocks, taken by one present at a time: one that finds another holding them counts
// nothing rather than wait.
static pthread_mutex_t batch_gate = PTHREAD_MUTEX_INITIALIZER;
static struct message batch;
static int connection = -1;
static int64_t last_send;
static int64_t last_connect = INT64_MIN / 2;
static int64_t second_start;
static int second_frames;
static int steady;

static int64_t now_ns(void) {
    struct timespec ts;
    if (clock_gettime(CLOCK_MONOTONIC, &ts) != 0) {
        return -1;
    }
    return (int64_t)ts.tv_sec * SECOND_NS + ts.tv_nsec;
}

static int listed(const char *const *list, const char *value) {
    for (; *list; list++) {
        if (strcmp(*list, value) == 0) {
            return 1;
        }
    }
    return 0;
}

static void cut_to_folder(char *path) {
    char *slash = strrchr(path, '/');
    if (slash) {
        *slash = '\0';
    }
}

static int find_layer_folder(void) {
    Dl_info info;
    if (dladdr((void *)&find_layer_folder, &info) == 0 || !info.dli_fname || !realpath(info.dli_fname, layer_folder)) {
        return 0;
    }
    cut_to_folder(layer_folder);
    return 1;
}

// A seccomp filter may kill a process for a socket call, as Chromium's GPU process's does.
static int filtered(void) {
    FILE *status = fopen("/proc/self/status", "re");
    if (!status) {
        return 1;
    }
    char line[256];
    int mode = 0;
    while (fgets(line, sizeof line, status)) {
        if (sscanf(line, "Seccomp: %d", &mode) == 1) {
            break;
        }
    }
    fclose(status);
    return mode != 0;
}

// thermi's own programs live in the layer's folder, and their GTK windows may draw with Vulkan.
static int kept_out(void) {
    char program[PATH_MAX];
    ssize_t length = readlink("/proc/self/exe", program, sizeof program - 1);
    if (length <= 0 || !find_layer_folder() || filtered()) {
        return 1;
    }
    program[length] = '\0';
    const char *name = strrchr(program, '/') ? strrchr(program, '/') + 1 : program;
    cut_to_folder(program);
    if (strcmp(program, layer_folder) == 0 || listed(compositors, name)) {
        return 1;
    }
    const char *game = getenv("SteamGameId");
    return game && listed(refused_games, game);
}

// A child of a fork shares its parent's connection, whose process the service took from the parent: it starts its own.
static void forked(void) {
    if (connection >= 0) {
        close(connection);
    }
    connection = -1;
    batch.count = 0;
    pthread_mutex_init(&batch_gate, NULL);
}

static void decide(void) {
    batch.magic = MESSAGE_MAGIC;
    batch.version = MESSAGE_VERSION;
    if (!kept_out() && pthread_atfork(NULL, NULL, forked) == 0) {
        atomic_store(&counting, 1);
    }
}

// The service's user owns the file the package put beside the library; inside a user namespace that maps it not, it and
// the service both show as the overflow user.
static int trusted(int socket_fd, int named) {
    struct ucred peer;
    socklen_t size = sizeof peer;
    if (getsockopt(socket_fd, SOL_SOCKET, SO_PEERCRED, &peer, &size) != 0 || size != sizeof peer) {
        return 0;
    }
    if (peer.uid == 0 || (named && peer.uid == getuid())) {
        return 1;
    }
    char owner_file[PATH_MAX];
    struct stat owner;
    return snprintf(owner_file, sizeof owner_file, "%s/%s", layer_folder, OWNER_FILE) < (int)sizeof owner_file
           && stat(owner_file, &owner) == 0 && owner.st_uid == peer.uid && (peer.uid != OVERFLOW_UID || getuid() != OVERFLOW_UID);
}

static void connect_service(int64_t now) {
    last_connect = now;
    const char *named = getenv("THERMI_FRAMES_SOCKET");
    int is_named = named && *named;
    const char *name = is_named ? named : DEFAULT_SOCKET;
    struct sockaddr_un address = {.sun_family = AF_UNIX};
    size_t length = strlen(name);
    if (length + 1 > sizeof address.sun_path) {
        return;
    }
    memcpy(address.sun_path + 1, name, length);
    int fd = socket(AF_UNIX, SOCK_SEQPACKET | SOCK_CLOEXEC | SOCK_NONBLOCK, 0);
    if (fd < 0) {
        return;
    }
    socklen_t size = (socklen_t)(offsetof(struct sockaddr_un, sun_path) + 1 + length);
    if (connect(fd, (struct sockaddr *)&address, size) != 0 || !trusted(fd, is_named)) {
        close(fd);
        return;
    }
    connection = fd;
}

static void send_batch(int64_t now) {
    last_send = now;
    if (connection < 0 && steady && now - last_connect >= CONNECT_EVERY_NS) {
        connect_service(now);
    }
    if (connection >= 0 && batch.count > 0) {
        size_t size = offsetof(struct message, times) + batch.count * sizeof batch.times[0];
        // A full queue drops this batch; anything else means the service is gone, and a later connect finds it again.
        if (send(connection, &batch, size, MSG_DONTWAIT | MSG_NOSIGNAL) < 0 && errno != EAGAIN && errno != EWOULDBLOCK) {
            close(connection);
            connection = -1;
        }
    }
    batch.count = 0;
}

void frames_count(void) {
    if (!atomic_load_explicit(&counting, memory_order_relaxed) || pthread_mutex_trylock(&batch_gate) != 0) {
        return;
    }
    int64_t now = now_ns();
    if (now >= 0) {
        if (now - second_start >= SECOND_NS) {
            steady = second_frames >= STEADY_FRAMES;
            second_start = now;
            second_frames = 0;
        }
        second_frames++;
        batch.times[batch.count++] = (uint64_t)now;
        if (batch.count == BATCH || now - last_send >= SEND_EVERY_NS) {
            send_batch(now);
        }
    }
    pthread_mutex_unlock(&batch_gate);
}

// What a device counted before it goes is sent at once, as no present of its will send it later.
void frames_flush(void) {
    if (!atomic_load_explicit(&counting, memory_order_relaxed) || pthread_mutex_trylock(&batch_gate) != 0) {
        return;
    }
    int64_t now = now_ns();
    if (now >= 0 && batch.count > 0) {
        send_batch(now);
    }
    pthread_mutex_unlock(&batch_gate);
}

__attribute__((destructor)) static void unloaded(void) {
    if (connection >= 0) {
        close(connection);
        connection = -1;
    }
}

void frames_start(void) { pthread_once(&decided, decide); }
