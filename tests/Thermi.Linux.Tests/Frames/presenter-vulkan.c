// The presenter's Vulkan setup: its instance, its surface on each kind of display, its device, swapchain and the
// commands each frame submits, and the instances and devices it only looks at.

#define _GNU_SOURCE
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#define VK_USE_PLATFORM_XCB_KHR
#define VK_USE_PLATFORM_WAYLAND_KHR
#include <vulkan/vulkan.h>
#include <xcb/xcb.h>
#include "presenter.h"

VkInstance make_instance(enum kind kind) {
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

VkSurfaceKHR make_surface(VkInstance instance, enum kind kind, int full) {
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

struct device make_device(VkInstance instance, VkSurfaceKHR surface) {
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

// On Wayland, a present in FIFO waits for the compositor's frame, which a headless GNOME Shell sends a window only as its
// stage repaints for something else: mailbox, as many games take, presents at the presenter's own pace.
static VkPresentModeKHR present_mode(struct device *device, VkSurfaceKHR surface, enum kind kind) {
    VkPresentModeKHR modes[8];
    uint32_t count = 8;
    VkResult listed = vkGetPhysicalDeviceSurfacePresentModesKHR(device->physical, surface, &count, modes);
    for (uint32_t i = 0; kind == WAYLAND && (listed == VK_SUCCESS || listed == VK_INCOMPLETE) && i < count; i++) {
        if (modes[i] == VK_PRESENT_MODE_MAILBOX_KHR) {
            return VK_PRESENT_MODE_MAILBOX_KHR;
        }
    }
    return VK_PRESENT_MODE_FIFO_KHR;
}

VkSwapchainKHR make_swapchain(struct device *device, VkSurfaceKHR surface, enum kind kind, uint32_t *images) {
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
                                     .presentMode = present_mode(device, surface, kind),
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
void record(struct device *device, VkSwapchainKHR swapchain, uint32_t images, VkCommandBuffer *buffers) {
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

// Each instance and device made and gone again, as an app that only looks at the GPUs does.
void look_at_devices(enum kind kind) {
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
