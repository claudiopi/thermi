// What the presenter's files share: its failures, its Vulkan setup, and its Wayland toplevel.
#ifndef PRESENTER_H
#define PRESENTER_H

#ifndef VK_USE_PLATFORM_WAYLAND_KHR
#define VK_USE_PLATFORM_WAYLAND_KHR
#endif
#include <stdint.h>
#include <vulkan/vulkan.h>
#include <wayland-client.h>

enum kind { HEADLESS, XCB, WAYLAND };

#define IMAGES 8

struct device {
    VkPhysicalDevice physical;
    VkDevice handle;
    VkQueue queue;
    uint32_t family;
};

// The size a Wayland compositor asks of a toplevel, which a swapchain on Wayland takes as its own.
extern VkExtent2D asked;

void fail(const char *what, VkResult result);
void check(const char *what, VkResult result);
VkSurfaceKHR make_toplevel(VkInstance instance, int full);

VkInstance make_instance(enum kind kind);
VkSurfaceKHR make_surface(VkInstance instance, enum kind kind, int full);
struct device make_device(VkInstance instance, VkSurfaceKHR surface);
VkSwapchainKHR make_swapchain(struct device *device, VkSurfaceKHR surface, enum kind kind, uint32_t *images);
void record(struct device *device, VkSwapchainKHR swapchain, uint32_t images, VkCommandBuffer *buffers);
void look_at_devices(enum kind kind);

#endif
