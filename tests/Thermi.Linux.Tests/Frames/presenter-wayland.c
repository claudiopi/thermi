// The presenter's Wayland toplevel, on the xdg-shell any desktop's compositor serves.
#include <pthread.h>
#include <stdlib.h>
#include <string.h>
#include "presenter.h"
#include "xdg-shell.h"

VkExtent2D asked = {256, 256};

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

VkSurfaceKHR make_toplevel(VkInstance instance, int full) {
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
