// What the presenter's files share: its failures, and its Wayland toplevel.
#ifndef PRESENTER_H
#define PRESENTER_H

#ifndef VK_USE_PLATFORM_WAYLAND_KHR
#define VK_USE_PLATFORM_WAYLAND_KHR
#endif
#include <vulkan/vulkan.h>
#include <wayland-client.h>

// The size a Wayland compositor asks of a toplevel, which a swapchain on Wayland takes as its own.
extern VkExtent2D asked;

void fail(const char *what, VkResult result);
void check(const char *what, VkResult result);
VkSurfaceKHR make_toplevel(VkInstance instance, int full);

#endif
