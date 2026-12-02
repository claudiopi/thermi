// The tests' game: a Vulkan program that presents at the rate it is given for the seconds it is given, to a headless
// surface or an X11 window, with whatever layers the loader brings, as a game does. It says its process id first, then,
// as it ends, how many presents it made, how many did not return VK_SUCCESS, and the longest present in microseconds.
// Usage: presenter <frames a second> <seconds> [headless|xcb|full|wayland|wayland-full] [threads <n>] [instances <n>] [fork] [sandbox]
// xcb presents to an X11 window of its own, which names its process as EWMH asks, and full to one that fills the screen,
// full screen as it maps; wayland and wayland-full to a Wayland toplevel, full screen for the latter, which the compositor
// knows the process of from its socket.
// threads presents from n threads at once, each with a device of its own; instances makes and destroys n instances and
// devices first, as DXVK does as it looks for adapters; fork forks a child as it starts presenting, which ends at once;
// sandbox makes an instance it keeps, then puts on a seccomp filter that kills the process for a socket call, as a
// browser's GPU process does.

#define _GNU_SOURCE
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

#define VK_USE_PLATFORM_XCB_KHR
#define VK_USE_PLATFORM_WAYLAND_KHR
#include <vulkan/vulkan.h>
#include <wayland-client.h>
#include <xcb/xcb.h>
#include "xdg-shell.h"

enum kind { HEADLESS, XCB, WAYLAND };

// The size a Wayland compositor asks of a toplevel, which a swapchain on Wayland takes as its own.
static VkExtent2D asked = {256, 256};

#define IMAGES 8

static void fail(const char *what, VkResult result) {
    fprintf(stderr, "presenter: %s failed with %d\n", what, (int)result);
    exit(3);
}

static void check(const char *what, VkResult result) {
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

static VkInstance make_instance(enum kind kind) {
    const char *extensions[] = {VK_KHR_SURFACE_EXTENSION_NAME, kind == HEADLESS ? VK_EXT_HEADLESS_SURFACE_EXTENSION_NAME
                                                               : kind == XCB    ? VK_KHR_XCB_SURFACE_EXTENSION_NAME
                                                                                : VK_KHR_WAYLAND_SURFACE_EXTENSION_NAME};
    VkApplicationInfo app = {.sType = VK_STRUCTURE_TYPE_APPLICATION_INFO, .pApplicationName = "presenter", .apiVersion = VK_API_VERSION_1_1};
    VkInstanceCreateInfo info = {
        .sType = VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO, .pApplicationInfo = &app, .enabledExtensionCount = 2, .ppEnabledExtensionNames = extensions};
    VkInstance instance;
    check("vkCreateInstance", vkCreateInstance(&info, NULL, &instance));
    return instance;
}

static xcb_atom_t atom(xcb_connection_t *x, const char *name) {
    xcb_intern_atom_reply_t *reply = xcb_intern_atom_reply(x, xcb_intern_atom(x, 0, (uint16_t)strlen(name), name), NULL);
    xcb_atom_t found = reply ? reply->atom : XCB_ATOM_NONE;
    free(reply);
    return found;
}

struct shown {
    struct wl_display *display;
    struct wl_compositor *compositor;
    struct xdg_wm_base *shell;
    int configured;
};

static void global_added(void *data, struct wl_registry *registry, uint32_t name, const char *interface, uint32_t version) {
    (void)version;
    struct shown *shown = data;
    if (strcmp(interface, wl_compositor_interface.name) == 0) {
        shown->compositor = wl_registry_bind(registry, name, &wl_compositor_interface, 1);
    } else if (strcmp(interface, xdg_wm_base_interface.name) == 0) {
        shown->shell = wl_registry_bind(registry, name, &xdg_wm_base_interface, 1);
    }
}

static void global_removed(void *data, struct wl_registry *registry, uint32_t name) {
    (void)data, (void)registry, (void)name;
}

static void pinged(void *data, struct xdg_wm_base *shell, uint32_t serial) {
    (void)data;
    xdg_wm_base_pong(shell, serial);
}

static void surface_configured(void *data, struct xdg_surface *surface, uint32_t serial) {
    ((struct shown *)data)->configured = 1;
    xdg_surface_ack_configure(surface, serial);
}

static void toplevel_configured(void *data, struct xdg_toplevel *toplevel, int32_t width, int32_t height, struct wl_array *states) {
    (void)data, (void)toplevel, (void)states;
    if (width > 0 && height > 0) {
        asked = (VkExtent2D){(uint32_t)width, (uint32_t)height};
    }
}

static void toplevel_closed(void *data, struct xdg_toplevel *toplevel) {
    (void)data, (void)toplevel;
}

static const struct wl_registry_listener registry_listener = {.global = global_added, .global_remove = global_removed};
static const struct xdg_wm_base_listener shell_listener = {.ping = pinged};
static const struct xdg_surface_listener surface_listener = {.configure = surface_configured};
static const struct xdg_toplevel_listener toplevel_listener = {.configure = toplevel_configured, .close = toplevel_closed};

// The compositor's pings and configures, answered all along, as a compositor takes a client that answers none for hung.
static void *dispatch(void *data) {
    while (wl_display_dispatch(((struct shown *)data)->display) != -1) {
    }
    return NULL;
}

static VkSurfaceKHR make_toplevel(VkInstance instance, int full) {
    struct shown *shown = calloc(1, sizeof *shown);
    shown->display = wl_display_connect(NULL);
    if (shown->display == NULL) {
        fail("wl_display_connect", VK_ERROR_INITIALIZATION_FAILED);
    }
    wl_registry_add_listener(wl_display_get_registry(shown->display), &registry_listener, shown);
    wl_display_roundtrip(shown->display);
    if (shown->compositor == NULL || shown->shell == NULL) {
        fail("xdg_wm_base", VK_ERROR_EXTENSION_NOT_PRESENT);
    }
    xdg_wm_base_add_listener(shown->shell, &shell_listener, NULL);
    struct wl_surface *window = wl_compositor_create_surface(shown->compositor);
    struct xdg_surface *xdg = xdg_wm_base_get_xdg_surface(shown->shell, window);
    xdg_surface_add_listener(xdg, &surface_listener, shown);
    struct xdg_toplevel *toplevel = xdg_surface_get_toplevel(xdg);
    xdg_toplevel_add_listener(toplevel, &toplevel_listener, NULL);
    xdg_toplevel_set_title(toplevel, "presenter");
    if (full) {
        xdg_toplevel_set_fullscreen(toplevel, NULL);
    }
    wl_surface_commit(window);
    while (!shown->configured && wl_display_dispatch(shown->display) != -1) {
    }
    pthread_t thread;
    if (pthread_create(&thread, NULL, dispatch, shown) != 0) {
        fail("pthread_create", VK_ERROR_INITIALIZATION_FAILED);
    }
    pthread_detach(thread);
    VkWaylandSurfaceCreateInfoKHR info = {.sType = VK_STRUCTURE_TYPE_WAYLAND_SURFACE_CREATE_INFO_KHR, .display = shown->display, .surface = window};
    VkSurfaceKHR surface;
    check("vkCreateWaylandSurfaceKHR", vkCreateWaylandSurfaceKHR(instance, &info, NULL, &surface));
    return surface;
}

static VkSurfaceKHR make_surface(VkInstance instance, enum kind kind, int full) {
    VkSurfaceKHR surface;
    if (kind == WAYLAND) {
        return make_toplevel(instance, full);
    }
    if (kind == HEADLESS) {
        PFN_vkCreateHeadlessSurfaceEXT create = (PFN_vkCreateHeadlessSurfaceEXT)vkGetInstanceProcAddr(instance, "vkCreateHeadlessSurfaceEXT");
        VkHeadlessSurfaceCreateInfoEXT info = {.sType = VK_STRUCTURE_TYPE_HEADLESS_SURFACE_CREATE_INFO_EXT};
        check("vkCreateHeadlessSurfaceEXT", create ? create(instance, &info, NULL, &surface) : VK_ERROR_EXTENSION_NOT_PRESENT);
        return surface;
    }
    xcb_connection_t *x = xcb_connect(NULL, NULL);
    xcb_screen_t *screen = xcb_setup_roots_iterator(xcb_get_setup(x)).data;
    xcb_window_t window = xcb_generate_id(x);
    uint16_t width = full ? screen->width_in_pixels : 256, height = full ? screen->height_in_pixels : 256;
    xcb_create_window(x, XCB_COPY_FROM_PARENT, window, screen->root, 0, 0, width, height, 0, XCB_WINDOW_CLASS_INPUT_OUTPUT, screen->root_visual, 0, NULL);
    uint32_t pid = (uint32_t)getpid();
    xcb_change_property(x, XCB_PROP_MODE_REPLACE, window, atom(x, "_NET_WM_PID"), XCB_ATOM_CARDINAL, 32, 1, &pid);
    if (full) {
        xcb_atom_t state = atom(x, "_NET_WM_STATE_FULLSCREEN");
        xcb_change_property(x, XCB_PROP_MODE_REPLACE, window, atom(x, "_NET_WM_STATE"), XCB_ATOM_ATOM, 32, 1, &state);
    }
    xcb_map_window(x, window);
    xcb_flush(x);
    VkXcbSurfaceCreateInfoKHR info = {.sType = VK_STRUCTURE_TYPE_XCB_SURFACE_CREATE_INFO_KHR, .connection = x, .window = window};
    check("vkCreateXcbSurfaceKHR", vkCreateXcbSurfaceKHR(instance, &info, NULL, &surface));
    return surface;
}

struct device {
    VkPhysicalDevice physical;
    VkDevice handle;
    VkQueue queue;
    uint32_t family;
};

static struct device make_device(VkInstance instance, VkSurfaceKHR surface) {
    struct device device = {0};
    uint32_t count = 1;
    VkResult enumerated = vkEnumeratePhysicalDevices(instance, &count, &device.physical);
    if (count == 0 || (enumerated != VK_SUCCESS && enumerated != VK_INCOMPLETE)) {
        fail("vkEnumeratePhysicalDevices", enumerated);
    }
    VkBool32 presents = VK_FALSE;
    check("vkGetPhysicalDeviceSurfaceSupportKHR", vkGetPhysicalDeviceSurfaceSupportKHR(device.physical, 0, surface, &presents));
    if (!presents) {
        fail("presenting from queue family 0", VK_ERROR_FEATURE_NOT_PRESENT);
    }
    float priority = 1;
    VkDeviceQueueCreateInfo queue = {.sType = VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO, .queueCount = 1, .pQueuePriorities = &priority};
    const char *extensions[] = {VK_KHR_SWAPCHAIN_EXTENSION_NAME};
    VkDeviceCreateInfo info = {.sType = VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO,
                               .queueCreateInfoCount = 1,
                               .pQueueCreateInfos = &queue,
                               .enabledExtensionCount = 1,
                               .ppEnabledExtensionNames = extensions};
    check("vkCreateDevice", vkCreateDevice(device.physical, &info, NULL, &device.handle));
    vkGetDeviceQueue(device.handle, 0, 0, &device.queue);
    return device;
}

static VkSwapchainKHR make_swapchain(struct device *device, VkSurfaceKHR surface, uint32_t *images) {
    VkSurfaceCapabilitiesKHR capabilities;
    check("vkGetPhysicalDeviceSurfaceCapabilitiesKHR", vkGetPhysicalDeviceSurfaceCapabilitiesKHR(device->physical, surface, &capabilities));
    VkSurfaceFormatKHR format;
    uint32_t formats = 1;
    VkResult listed = vkGetPhysicalDeviceSurfaceFormatsKHR(device->physical, surface, &formats, &format);
    if (formats == 0 || (listed != VK_SUCCESS && listed != VK_INCOMPLETE)) {
        fail("vkGetPhysicalDeviceSurfaceFormatsKHR", listed);
    }
    VkExtent2D extent = capabilities.currentExtent.width == UINT32_MAX ? asked : capabilities.currentExtent;
    uint32_t wanted = capabilities.minImageCount + 1;
    if (capabilities.maxImageCount && wanted > capabilities.maxImageCount) {
        wanted = capabilities.maxImageCount;
    }
    VkSwapchainCreateInfoKHR info = {.sType = VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR,
                                     .surface = surface,
                                     .minImageCount = wanted,
                                     .imageFormat = format.format,
                                     .imageColorSpace = format.colorSpace,
                                     .imageExtent = extent,
                                     .imageArrayLayers = 1,
                                     .imageUsage = VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT,
                                     .preTransform = capabilities.currentTransform,
                                     .compositeAlpha = VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR,
                                     .presentMode = VK_PRESENT_MODE_FIFO_KHR,
                                     .clipped = VK_TRUE};
    VkSwapchainKHR swapchain;
    check("vkCreateSwapchainKHR", vkCreateSwapchainKHR(device->handle, &info, NULL, &swapchain));
    *images = IMAGES;
    VkImage handles[IMAGES];
    VkResult got = vkGetSwapchainImagesKHR(device->handle, swapchain, images, handles);
    if (got != VK_SUCCESS && got != VK_INCOMPLETE) {
        fail("vkGetSwapchainImagesKHR", got);
    }
    return swapchain;
}

// Each image is only moved to the layout a present takes, as nothing looks at what it shows.
static void record(struct device *device, VkSwapchainKHR swapchain, uint32_t images, VkCommandBuffer *buffers) {
    VkImage handles[IMAGES];
    check("vkGetSwapchainImagesKHR", vkGetSwapchainImagesKHR(device->handle, swapchain, &images, handles));
    VkCommandPoolCreateInfo pool_info = {.sType = VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, .queueFamilyIndex = 0};
    VkCommandPool pool;
    check("vkCreateCommandPool", vkCreateCommandPool(device->handle, &pool_info, NULL, &pool));
    VkCommandBufferAllocateInfo allocate = {
        .sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, .commandPool = pool, .level = VK_COMMAND_BUFFER_LEVEL_PRIMARY, .commandBufferCount = images};
    check("vkAllocateCommandBuffers", vkAllocateCommandBuffers(device->handle, &allocate, buffers));
    for (uint32_t i = 0; i < images; i++) {
        VkCommandBufferBeginInfo begin = {.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO};
        check("vkBeginCommandBuffer", vkBeginCommandBuffer(buffers[i], &begin));
        VkImageMemoryBarrier barrier = {.sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
                                        .oldLayout = VK_IMAGE_LAYOUT_UNDEFINED,
                                        .newLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
                                        .srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                                        .dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
                                        .image = handles[i],
                                        .subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1}};
        vkCmdPipelineBarrier(buffers[i], VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, 0, 0, NULL, 0, NULL, 1, &barrier);
        check("vkEndCommandBuffer", vkEndCommandBuffer(buffers[i]));
    }
}

struct run {
    double rate;
    double seconds;
    enum kind kind;
    int full;
    long presents;
    long unlike;
    int64_t longest;
};

// Each instance and device made and gone again, as an app that only looks at the GPUs does.
static void look_at_devices(enum kind kind) {
    VkInstance instance = make_instance(kind);
    uint32_t count = 1;
    VkPhysicalDevice physical;
    VkResult enumerated = vkEnumeratePhysicalDevices(instance, &count, &physical);
    if (count > 0 && (enumerated == VK_SUCCESS || enumerated == VK_INCOMPLETE)) {
        float priority = 1;
        VkDeviceQueueCreateInfo queue = {.sType = VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO, .queueCount = 1, .pQueuePriorities = &priority};
        VkDeviceCreateInfo info = {.sType = VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO, .queueCreateInfoCount = 1, .pQueueCreateInfos = &queue};
        VkDevice device;
        check("vkCreateDevice", vkCreateDevice(physical, &info, NULL, &device));
        vkDestroyDevice(device, NULL);
    }
    vkDestroyInstance(instance, NULL);
}

static void *present_for(void *argument) {
    struct run *run = argument;
    VkInstance instance = make_instance(run->kind);
    VkSurfaceKHR surface = make_surface(instance, run->kind, run->full);
    struct device device = make_device(instance, surface);
    uint32_t images;
    VkSwapchainKHR swapchain = make_swapchain(&device, surface, &images);
    VkCommandBuffer buffers[IMAGES];
    record(&device, swapchain, images, buffers);

    VkSemaphoreCreateInfo semaphore_info = {.sType = VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO};
    VkFenceCreateInfo fence_info = {.sType = VK_STRUCTURE_TYPE_FENCE_CREATE_INFO};
    VkSemaphore acquired, drawn;
    VkFence done;
    check("vkCreateSemaphore", vkCreateSemaphore(device.handle, &semaphore_info, NULL, &acquired));
    check("vkCreateSemaphore", vkCreateSemaphore(device.handle, &semaphore_info, NULL, &drawn));
    check("vkCreateFence", vkCreateFence(device.handle, &fence_info, NULL, &done));

    int64_t start = now_ns();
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
        int64_t before = now_ns();
        VkResult result = vkQueuePresentKHR(device.queue, &present);
        int64_t took = now_ns() - before;
        run->longest = took > run->longest ? took : run->longest;
        run->presents++;
        run->unlike += result != VK_SUCCESS;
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
        fprintf(stderr, "Usage: presenter <frames a second> <seconds> [headless|xcb|full|wayland|wayland-full] [threads <n>] [instances <n>] [fork] [sandbox]\n");
        return 2;
    }
    struct run base = {.rate = atof(argv[1]), .seconds = atof(argv[2]), .kind = HEADLESS};
    int threads = 1, instances = 0, forks = 0, sandboxed = 0;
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
        }
    }
    threads = threads < 1 ? 1 : threads > MAX_THREADS ? MAX_THREADS : threads;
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

    struct run runs[MAX_THREADS];
    pthread_t started[MAX_THREADS];
    for (int i = 0; i < threads; i++) {
        runs[i] = base;
        if (pthread_create(&started[i], NULL, present_for, &runs[i]) != 0) {
            fail("pthread_create", VK_ERROR_INITIALIZATION_FAILED);
        }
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
    if (kept) {
        vkDestroyInstance(kept, NULL);
    }
    printf("presented %ld unlike %ld longest %lld\n", presents, unlike, (long long)(longest / 1000));
    fflush(stdout);
    return 0;
}
