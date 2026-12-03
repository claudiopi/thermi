// The tests' game: a Vulkan program that presents at the rate it is given for the seconds it is given, to a headless
// surface or an X11 window, with whatever layers the loader brings, as a game does. It says its process id first, then
// "presenting" once a present first succeeds, as a test reads the service only from then on, past a slow driver's start,
// and as it ends how many presents it made, how many did not return VK_SUCCESS, and the longest present in microseconds.
// Usage: presenter <frames a second> <seconds> [headless|xcb|full|wayland|wayland-full] [threads <n>] [instances <n>]
//        [fork] [sandbox] [held]
// xcb presents to an X11 window of its own, which names its process as EWMH asks, and full to one that fills the
// screen, full screen as it maps; wayland and wayland-full to a Wayland toplevel, full screen for the latter, which the
// compositor knows the process of from its socket. threads presents from n threads at once, each with a device of its
// own, whose presents of a frame set off as one, to meet in the layer as a game's threads' may; instances makes and
// destroys n instances and devices first, as DXVK does as it looks for adapters; fork forks a child as it starts
// presenting, which ends at once; sandbox makes an instance it keeps, then puts on a seccomp filter that kills the
// process for a socket call, as a browser's GPU process does. held makes all it presents with, says "set up", and presents
// only once a line or the end comes on its standard input, so a window of seconds a test starts then holds no driver's start.

#define _GNU_SOURCE
#include <stdatomic.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <pthread.h>
#include <string.h>
#include <linux/filter.h>
#include <linux/seccomp.h>
#include <stddef.h>
#include <sys/prctl.h>
#include <sys/syscall.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

#include "presenter.h"

void fail(const char *what, VkResult result) {
    fprintf(stderr, "presenter: %s failed with %d\n", what, (int)result);
    exit(3);
}

void check(const char *what, VkResult result) {
    if (result != VK_SUCCESS) {
        fail(what, result);
    }
}

static int64_t now_ns(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (int64_t)ts.tv_sec * 1000000000ll + ts.tv_nsec;
}

static void sleep_until(int64_t at) {
    struct timespec ts = {.tv_sec = at / 1000000000ll, .tv_nsec = at % 1000000000ll};
    while (clock_nanosleep(CLOCK_MONOTONIC, TIMER_ABSTIME, &ts, NULL) != 0) {
    }
}

struct run {
    double rate;
    double seconds;
    enum kind kind;
    int full;
    int threads;
    pthread_barrier_t *held;
    long presents, unlike;
    int64_t longest;
};

static void *present_for(void *argument) {
    struct run *run = argument;
    VkInstance instance = make_instance(run->kind);
    VkSurfaceKHR surface = make_surface(instance, run->kind, run->full);
    struct device device = make_device(instance, surface);
    uint32_t images;
    VkSwapchainKHR swapchain = make_swapchain(&device, surface, run->kind, &images);
    VkCommandBuffer buffers[IMAGES];
    record(&device, swapchain, images, buffers);

    VkSemaphoreCreateInfo semaphore_info = {.sType = VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO};
    VkFenceCreateInfo fence_info = {.sType = VK_STRUCTURE_TYPE_FENCE_CREATE_INFO};
    VkSemaphore acquired, drawn;
    VkFence done;
    check("vkCreateSemaphore", vkCreateSemaphore(device.handle, &semaphore_info, NULL, &acquired));
    check("vkCreateSemaphore", vkCreateSemaphore(device.handle, &semaphore_info, NULL, &drawn));
    check("vkCreateFence", vkCreateFence(device.handle, &fence_info, NULL, &done));
    // Once as every thread is set up, and again as the test lets them go.
    for (int i = 0; run->held && i < 2; i++) {
        pthread_barrier_wait(run->held);
    }

    int64_t start = 0;
    int64_t frames = (int64_t)(run->rate * run->seconds + 0.5);
    for (int64_t frame = 0; frame < frames; frame++) {
        sleep_until(start + (int64_t)((double)frame * 1e9 / run->rate));
        uint32_t index;
        // A window the window manager sized again keeps taking frames of the swapchain's size, as the driver scales them.
        VkResult got = vkAcquireNextImageKHR(device.handle, swapchain, UINT64_MAX, acquired, VK_NULL_HANDLE, &index);
        check("vkAcquireNextImageKHR", got == VK_SUBOPTIMAL_KHR ? VK_SUCCESS : got);
        VkPipelineStageFlags stage = VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT;
        VkSubmitInfo submit = {.sType = VK_STRUCTURE_TYPE_SUBMIT_INFO,
                               .waitSemaphoreCount = 1,
                               .pWaitSemaphores = &acquired,
                               .pWaitDstStageMask = &stage,
                               .commandBufferCount = 1,
                               .pCommandBuffers = &buffers[index],
                               .signalSemaphoreCount = 1,
                               .pSignalSemaphores = &drawn};
        check("vkQueueSubmit", vkQueueSubmit(device.queue, 1, &submit, done));
        VkPresentInfoKHR present = {.sType = VK_STRUCTURE_TYPE_PRESENT_INFO_KHR,
                                    .waitSemaphoreCount = 1,
                                    .pWaitSemaphores = &drawn,
                                    .swapchainCount = 1,
                                    .pSwapchains = &swapchain,
                                    .pImageIndices = &index};
        static atomic_long set_off;
        for (atomic_fetch_add(&set_off, 1); atomic_load(&set_off) < (frame + 1) * run->threads;) {}
        start = frame == 0 ? now_ns() : start;
        int64_t before = now_ns();
        VkResult result = vkQueuePresentKHR(device.queue, &present);
        int64_t took = now_ns() - before;
        run->longest = took > run->longest ? took : run->longest;
        run->presents++;
        run->unlike += result != VK_SUCCESS;
        static atomic_int said;
        if (result >= VK_SUCCESS && !atomic_exchange(&said, 1)) {
            printf("presenting\n");
            fflush(stdout);
        }
        check("vkWaitForFences", vkWaitForFences(device.handle, 1, &done, VK_TRUE, UINT64_MAX));
        check("vkResetFences", vkResetFences(device.handle, 1, &done));
    }

    vkDeviceWaitIdle(device.handle);
    vkDestroyFence(device.handle, done, NULL);
    vkDestroySemaphore(device.handle, drawn, NULL);
    vkDestroySemaphore(device.handle, acquired, NULL);
    vkDestroySwapchainKHR(device.handle, swapchain, NULL);
    vkDestroyDevice(device.handle, NULL);
    vkDestroySurfaceKHR(instance, surface, NULL);
    vkDestroyInstance(instance, NULL);
    return NULL;
}

#define MAX_THREADS 4

static void sandbox(void) {
    struct sock_filter rules[] = {
        BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, nr)),
        BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, __NR_socket, 0, 1),
        BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_KILL_PROCESS),
        BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ALLOW),
    };
    struct sock_fprog program = {.len = sizeof rules / sizeof rules[0], .filter = rules};
    if (prctl(PR_SET_NO_NEW_PRIVS, 1, 0, 0, 0) != 0 || prctl(PR_SET_SECCOMP, SECCOMP_MODE_FILTER, &program) != 0) {
        fail("seccomp", VK_ERROR_INITIALIZATION_FAILED);
    }
}

int main(int argc, char **argv) {
    if (argc < 3) {
        fprintf(stderr, "Usage: presenter <frames a second> <seconds> [headless|xcb|full|wayland|wayland-full] [threads <n>]"
                        " [instances <n>] [fork] [sandbox] [held]\n");
        return 2;
    }
    struct run base = {.rate = atof(argv[1]), .seconds = atof(argv[2]), .kind = HEADLESS};
    int threads = 1, instances = 0, forks = 0, sandboxed = 0, held = 0;
    for (int i = 3; i < argc; i++) {
        if (strcmp(argv[i], "xcb") == 0 || strcmp(argv[i], "full") == 0) {
            base.kind = XCB;
            base.full = strcmp(argv[i], "full") == 0;
        } else if (strcmp(argv[i], "wayland") == 0 || strcmp(argv[i], "wayland-full") == 0) {
            base.kind = WAYLAND;
            base.full = strcmp(argv[i], "wayland-full") == 0;
        } else if (strcmp(argv[i], "threads") == 0 && i + 1 < argc) {
            threads = atoi(argv[++i]);
        } else if (strcmp(argv[i], "instances") == 0 && i + 1 < argc) {
            instances = atoi(argv[++i]);
        } else if (strcmp(argv[i], "fork") == 0) {
            forks = 1;
        } else if (strcmp(argv[i], "sandbox") == 0) {
            sandboxed = 1;
        } else if (strcmp(argv[i], "held") == 0) {
            held = 1;
        }
    }
    base.threads = threads = threads < 1 ? 1 : threads > MAX_THREADS ? MAX_THREADS : threads;
    printf("pid %d\n", (int)getpid());
    fflush(stdout);

    for (int i = 0; i < instances; i++) {
        look_at_devices(base.kind);
    }
    // Kept to the end, so the loader keeps the layer, which decided before the filter, loaded.
    VkInstance kept = sandboxed ? make_instance(base.kind) : VK_NULL_HANDLE;
    if (sandboxed) {
        sandbox();
    }

    pthread_barrier_t barrier;
    if (held && pthread_barrier_init(&barrier, NULL, (unsigned)threads + 1) != 0) {
        fail("pthread_barrier_init", VK_ERROR_INITIALIZATION_FAILED);
    }
    base.held = held ? &barrier : NULL;
    struct run runs[MAX_THREADS];
    pthread_t started[MAX_THREADS];
    for (int i = 0; i < threads; i++) {
        runs[i] = base;
        if (pthread_create(&started[i], NULL, present_for, &runs[i]) != 0) {
            fail("pthread_create", VK_ERROR_INITIALIZATION_FAILED);
        }
    }
    if (held) {
        pthread_barrier_wait(&barrier);
        printf("set up\n");
        fflush(stdout);
        for (int c = getchar(); c != '\n' && c != EOF; c = getchar()) {
        }
        pthread_barrier_wait(&barrier);
    }
    if (forks) {
        sleep_until(now_ns() + 1500000000ll);
        pid_t child = fork();
        if (child == 0) {
            sleep_until(now_ns() + 2000000000ll);
            _exit(0);
        }
        waitpid(child, NULL, 0);
    }
    long presents = 0, unlike = 0;
    int64_t longest = 0;
    for (int i = 0; i < threads; i++) {
        pthread_join(started[i], NULL);
        presents += runs[i].presents;
        unlike += runs[i].unlike;
        longest = runs[i].longest > longest ? runs[i].longest : longest;
    }
    if (held) {
        pthread_barrier_destroy(&barrier);
    }
    vkDestroyInstance(kept, NULL);
    printf("presented %ld unlike %ld longest %lld\n", presents, unlike, (long long)(longest / 1000));
    fflush(stdout);
    return 0;
}
