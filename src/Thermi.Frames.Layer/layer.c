// thermi's Vulkan layer (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md): it counts each vkQueuePresentKHR of the
// program it is loaded into and sends the times to thermi's sensor service. It runs in other people's programs, games
// above all, so it changes no call, never waits on a present, and gives up on itself rather than on the program. This
// file is its chain into the loader; frames.c counts and sends.

#include <pthread.h>
#include <stdatomic.h>
#include <string.h>

#include <vulkan/vk_layer.h>
#include <vulkan/vulkan.h>

#include "frames.h"

#define EXPORT __attribute__((visibility("default")))

struct device {
    _Atomic(void *) key;
    PFN_vkQueuePresentKHR present;
    PFN_vkDestroyDevice destroy;
};

#define DEVICES 64

static struct device devices[DEVICES];
static pthread_mutex_t devices_gate = PTHREAD_MUTEX_INITIALIZER;
static _Atomic(PFN_vkGetInstanceProcAddr) next_instance_proc;
static _Atomic(PFN_vkGetDeviceProcAddr) next_device_proc;

static void *key_of(const void *handle) { return *(void *const *)handle; }

static struct device *device_of(void *key) {
    for (int i = 0; i < DEVICES; i++) {
        if (atomic_load_explicit(&devices[i].key, memory_order_acquire) == key) {
            return &devices[i];
        }
    }
    return NULL;
}

static VKAPI_ATTR VkResult VKAPI_CALL thermi_QueuePresentKHR(VkQueue queue, const VkPresentInfoKHR *info) {
    struct device *device = device_of(key_of(queue));
    if (!device) {
        // Only a queue of a device destroyed meanwhile, which Vulkan forbids, finds none.
        return VK_ERROR_DEVICE_LOST;
    }
    frames_count();
    return device->present(queue, info);
}

static VKAPI_ATTR void VKAPI_CALL thermi_DestroyDevice(VkDevice handle, const VkAllocationCallbacks *allocator) {
    frames_flush();
    PFN_vkDestroyDevice destroy = NULL;
    pthread_mutex_lock(&devices_gate);
    struct device *device = device_of(key_of(handle));
    if (device) {
        destroy = device->destroy;
        atomic_store_explicit(&device->key, NULL, memory_order_release);
    }
    pthread_mutex_unlock(&devices_gate);
    if (!destroy) {
        destroy = (PFN_vkDestroyDevice)atomic_load(&next_device_proc)(handle, "vkDestroyDevice");
    }
    destroy(handle, allocator);
}

static void keep_device(VkDevice handle, PFN_vkGetDeviceProcAddr next) {
    pthread_mutex_lock(&devices_gate);
    struct device *free_slot = device_of(NULL);
    if (free_slot) {
        free_slot->present = (PFN_vkQueuePresentKHR)next(handle, "vkQueuePresentKHR");
        free_slot->destroy = (PFN_vkDestroyDevice)next(handle, "vkDestroyDevice");
        if (free_slot->present && free_slot->destroy) {
            atomic_store_explicit(&free_slot->key, key_of(handle), memory_order_release);
        }
    }
    pthread_mutex_unlock(&devices_gate);
}

static VkLayerInstanceCreateInfo *instance_link(const VkInstanceCreateInfo *info) {
    VkLayerInstanceCreateInfo *link = (VkLayerInstanceCreateInfo *)info->pNext;
    while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) {
        link = (VkLayerInstanceCreateInfo *)link->pNext;
    }
    return link;
}

static VkLayerDeviceCreateInfo *device_link(const VkDeviceCreateInfo *info) {
    VkLayerDeviceCreateInfo *link = (VkLayerDeviceCreateInfo *)info->pNext;
    while (link && !(link->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO && link->function == VK_LAYER_LINK_INFO)) {
        link = (VkLayerDeviceCreateInfo *)link->pNext;
    }
    return link;
}

static VKAPI_ATTR VkResult VKAPI_CALL thermi_CreateInstance(const VkInstanceCreateInfo *info, const VkAllocationCallbacks *allocator,
                                                            VkInstance *instance) {
    VkLayerInstanceCreateInfo *link = instance_link(info);
    if (!link) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }
    PFN_vkGetInstanceProcAddr next = link->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    PFN_vkCreateInstance create = (PFN_vkCreateInstance)next(VK_NULL_HANDLE, "vkCreateInstance");
    if (!create) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }
    atomic_store(&next_instance_proc, next);
    frames_start();
    return create(info, allocator, instance);
}

static VKAPI_ATTR VkResult VKAPI_CALL thermi_CreateDevice(VkPhysicalDevice physical, const VkDeviceCreateInfo *info,
                                                          const VkAllocationCallbacks *allocator, VkDevice *handle) {
    VkLayerDeviceCreateInfo *link = device_link(info);
    if (!link) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }
    PFN_vkGetInstanceProcAddr next_instance = link->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    PFN_vkGetDeviceProcAddr next = link->u.pLayerInfo->pfnNextGetDeviceProcAddr;
    link->u.pLayerInfo = link->u.pLayerInfo->pNext;
    PFN_vkCreateDevice create = (PFN_vkCreateDevice)next_instance(VK_NULL_HANDLE, "vkCreateDevice");
    if (!create) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }
    VkResult result = create(physical, info, allocator, handle);
    if (result == VK_SUCCESS) {
        atomic_store(&next_device_proc, next);
        keep_device(*handle, next);
    }
    return result;
}

EXPORT VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL thermi_GetDeviceProcAddr(VkDevice handle, const char *name);

EXPORT VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL thermi_GetInstanceProcAddr(VkInstance instance, const char *name) {
    if (strcmp(name, "vkGetInstanceProcAddr") == 0) {
        return (PFN_vkVoidFunction)thermi_GetInstanceProcAddr;
    }
    if (strcmp(name, "vkCreateInstance") == 0) {
        return (PFN_vkVoidFunction)thermi_CreateInstance;
    }
    if (strcmp(name, "vkCreateDevice") == 0) {
        return (PFN_vkVoidFunction)thermi_CreateDevice;
    }
    if (strcmp(name, "vkGetDeviceProcAddr") == 0) {
        return (PFN_vkVoidFunction)thermi_GetDeviceProcAddr;
    }
    PFN_vkGetInstanceProcAddr next = atomic_load(&next_instance_proc);
    return next ? next(instance, name) : NULL;
}

// A device this layer keeps nothing for, as past its 64th, gets the next layer's functions: its presents go uncounted.
EXPORT VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL thermi_GetDeviceProcAddr(VkDevice handle, const char *name) {
    int kept = handle && device_of(key_of(handle));
    if (strcmp(name, "vkGetDeviceProcAddr") == 0) {
        return (PFN_vkVoidFunction)thermi_GetDeviceProcAddr;
    }
    if (kept && strcmp(name, "vkQueuePresentKHR") == 0) {
        return (PFN_vkVoidFunction)thermi_QueuePresentKHR;
    }
    if (kept && strcmp(name, "vkDestroyDevice") == 0) {
        return (PFN_vkVoidFunction)thermi_DestroyDevice;
    }
    PFN_vkGetDeviceProcAddr next = atomic_load(&next_device_proc);
    return next ? next(handle, name) : NULL;
}

EXPORT VKAPI_ATTR VkResult VKAPI_CALL thermi_NegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface *interface) {
    if (!interface || interface->sType != LAYER_NEGOTIATE_INTERFACE_STRUCT || interface->loaderLayerInterfaceVersion < 2) {
        return VK_ERROR_INITIALIZATION_FAILED;
    }
    interface->loaderLayerInterfaceVersion = 2;
    interface->pfnGetInstanceProcAddr = thermi_GetInstanceProcAddr;
    interface->pfnGetDeviceProcAddr = thermi_GetDeviceProcAddr;
    interface->pfnGetPhysicalDeviceProcAddr = NULL;
    return VK_SUCCESS;
}
