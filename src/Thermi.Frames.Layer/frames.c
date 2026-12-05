// thermi's layer's count and its connection to the service (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md).

#define _GNU_SOURCE
#include <dlfcn.h>
#include <errno.h>
#include <fcntl.h>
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

// Steam's app ids of the games found to refuse a layer they did not ship; none is known to.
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
static char socket_name[sizeof(((struct sockaddr_un *)0)->sun_path) - 1];
static int socket_named;
static int seccomp_seen;

// The batch, its connection and its clocks, taken by one present at a time: one that finds another holding them counts
// itself in missed rather than wait, which the holder stores before it lets go.
static pthread_mutex_t batch_gate = PTHREAD_MUTEX_INITIALIZER;
static atomic_int missed;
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

// Read whole into a buffer on the stack, with open and read alone, which any seccomp filter a process runs under allows.
static ssize_t read_file(const char *path, char *buffer, size_t size) {
    int fd = open(path, O_RDONLY | O_CLOEXEC);
    if (fd < 0) {
        return -1;
    }
    ssize_t total = 0;
    ssize_t got;
    while (total < (ssize_t)size - 1 && (got = read(fd, buffer + total, size - 1 - (size_t)total)) > 0) {
        total += got;
    }
    close(fd);
    buffer[total] = '\0';
    return total;
}

// The process's seccomp mode, or -1 where it cannot be read.
static int seccomp_mode(void) {
    char status[4096];
    if (read_file("/proc/self/status", status, sizeof status) <= 0) {
        return -1;
    }
    const char *line = strstr(status, "\nSeccomp:");
    return line ? atoi(line + sizeof "\nSeccomp:" - 1) : 0;
}

// A browser's sandboxed child, Chromium's, Electron's and CEF's with their --type, or Firefox's -contentproc, whose
// filter may kill it for a socket call. Wine's filter, which Proton puts on every game before it draws, allows one.
static int sandboxed_child(void) {
    char arguments[4096];
    ssize_t length = read_file("/proc/self/cmdline", arguments, sizeof arguments);
    for (ssize_t at = 0; at < length; at += (ssize_t)strlen(arguments + at) + 1) {
        if (strncmp(arguments + at, "--type=", 7) == 0 || strcmp(arguments + at, "-contentproc") == 0) {
            return 1;
        }
    }
    return 0;
}

static int filtered(void) {
    seccomp_seen = seccomp_mode();
    return seccomp_seen < 0 || seccomp_seen == 1 || (seccomp_seen == 2 && sandboxed_child());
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
    atomic_store(&missed, 0);
    pthread_mutex_init(&batch_gate, NULL);
}

// The socket's name is read once, as getenv on a present's thread could race the program's own setenv.
static void name_socket(void) {
    const char *named = getenv("THERMI_FRAMES_SOCKET");
    socket_named = named && *named && strlen(named) < sizeof socket_name;
    strcpy(socket_name, socket_named ? named : DEFAULT_SOCKET);
}

static void decide(void) {
    batch.magic = MESSAGE_MAGIC;
    batch.version = MESSAGE_VERSION;
    name_socket();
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

// A filter put on after the layer decided is a sandbox's, which may kill the process for the socket: it stops counting.
static void connect_service(int64_t now) {
    last_connect = now;
    if (seccomp_mode() != seccomp_seen) {
        atomic_store(&counting, 0);
        return;
    }
    struct sockaddr_un address = {.sun_family = AF_UNIX};
    size_t length = strlen(socket_name);
    memcpy(address.sun_path + 1, socket_name, length);
    int fd = socket(AF_UNIX, SOCK_SEQPACKET | SOCK_CLOEXEC | SOCK_NONBLOCK, 0);
    if (fd < 0) {
        return;
    }
    socklen_t size = (socklen_t)(offsetof(struct sockaddr_un, sun_path) + 1 + length);
    if (connect(fd, (struct sockaddr *)&address, size) != 0 || !trusted(fd, socket_named)) {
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

static void store(int64_t now) {
    if (now - second_start >= SECOND_NS) {
        // A second that ended long ago, as a burst before an hour of rest, says nothing of now.
        steady = second_frames >= STEADY_FRAMES && now - second_start < 2 * SECOND_NS;
        second_start = now;
        second_frames = 0;
    }
    second_frames++;
    batch.times[batch.count++] = (uint64_t)now;
    if (batch.count == BATCH || now - last_send >= SEND_EVERY_NS) {
        send_batch(now);
    }
}

// The presents that found the gate held came while this thread held it, so they take its time. One that misses after the
// exchange waits for the next to take the gate; a send that turned counting off, as a sandbox's filter does, drops them.
static void store_missed(int64_t now) {
    for (int left = atomic_exchange(&missed, 0); left > 0 && atomic_load_explicit(&counting, memory_order_relaxed); left--) {
        store(now);
    }
}

void frames_count(void) {
    if (!atomic_load_explicit(&counting, memory_order_relaxed)) {
        return;
    }
    if (pthread_mutex_trylock(&batch_gate) != 0) {
        atomic_fetch_add_explicit(&missed, 1, memory_order_relaxed);
        return;
    }
    int64_t now = now_ns();
    if (now >= 0) {
        store(now);
        store_missed(now);
    }
    pthread_mutex_unlock(&batch_gate);
}

// What a device counted before it goes is sent at once, as no present of its will send it later.
void frames_flush(void) {
    if (!atomic_load_explicit(&counting, memory_order_relaxed) || pthread_mutex_trylock(&batch_gate) != 0) {
        return;
    }
    int64_t now = now_ns();
    if (now >= 0) {
        store_missed(now);
        if (batch.count > 0) {
            send_batch(now);
        }
    }
    pthread_mutex_unlock(&batch_gate);
}

// Tried as a present's send tries it: an exit while another thread sends leaves the connection to the kernel rather than
// close a file the program may reuse, or wait on a thread that will not run again.
__attribute__((destructor)) static void unloaded(void) {
    atomic_store(&counting, 0);
    if (pthread_mutex_trylock(&batch_gate) != 0) {
        return;
    }
    if (connection >= 0) {
        close(connection);
        connection = -1;
    }
    pthread_mutex_unlock(&batch_gate);
}

void frames_start(void) { pthread_once(&decided, decide); }
