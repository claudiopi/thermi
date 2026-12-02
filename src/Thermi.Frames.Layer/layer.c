// thermi's Vulkan layer (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md): it counts each vkQueuePresentKHR of the
// program it is loaded into and sends the times to thermi's sensor service. It runs in other people's programs, games
// above all, so it changes no call, never waits on a present, and gives up on itself rather than on the program. This
// file is its chain into the loader; frames.c counts and sends.

#include <pthread.h>
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>

#include <vulkan/vk_layer.h>
#include <vulkan/vulkan.h>

#include "frames.h"

#define EXPORT __attribute__((visibility("default")))

// What the layer keeps of an instance or a device, by its dispatch key: the next layer's lookup, which differs from one
// instance's chain to another's, and the calls it wraps. An entry is taken again rather than freed, so a lookup that
// walks the list while another thread adds to it never reads freed memory; the lists go as the library unloads.
struct entry {
    _Atomic(void *) key;
    PFN_vkVoidFunction next_proc;
    PFN_vkVoidFunction present;
    PFN_vkVoidFunction destroy;
    struct entry *_Atomic next;
};

static struct entry *_Atomic instances;
static struct entry *_Atomic devices;
static pthread_mutex_t entries_gate = PTHREAD_MUTEX_INITIALIZER;

static pthread_once_t fork_handled = PTHREAD_ONCE_INIT;

static void *key_of(const void *handle) { return *(void *const *)handle; }

// A child of a fork whose other thread held the gate would wait on it for ever.
static void forked(void) { pthread_mutex_init(&entries_gate, NULL); }

static void handle_fork(void) { pthread_atfork(NULL, NULL, forked); }

// Freed only when nothing is kept, as the loader unloads the layer after the last instance went; at a program's exit
// with instances alive, another thread may still be presenting through them.
static int free_list(struct entry *_Atomic *list, int check) {
    for (struct entry *at = atomic_load(list); at; at = atomic_load(&at->next)) {
        if (check && atomic_load(&at->key)) {
            return 0;
        }
    }
    if (!check) {
        struct entry *at = atomic_exchange(list, NULL);
        while (at) {
            struct entry *next = atomic_load(&at->next);
            free(at);
            at = next;
        }
    }
    return 1;
}

__attribute__((destructor)) static void unloaded(void) {
    if (free_list(&instances, 1) && free_list(&devices, 1)) {
        free_list(&instances, 0);
        free_list(&devices, 0);
    }
}

static struct entry *find(struct entry *_Atomic *list, void *key) {
    for (struct entry *at = atomic_load_explicit(list, memory_order_acquire); at; at = atomic_load_explicit(&at->next, memory_order_acquire)) {
        if (atomic_load_explicit(&at->key, memory_order_acquire) == key) {
            return at;
        }
    }
    return NULL;
}

// An entry for key, its fields set before its key, which readers check first; NULL where memory ran out.
static struct entry *keep(struct entry *_Atomic *list, void *key, PFN_vkVoidFunction next_proc, PFN_vkVoidFunction present,
                          PFN_vkVoidFunction destroy) {
    pthread_mutex_lock(&entries_gate);
    struct entry *slot = find(list, NULL);
    if (!slot && (slot = calloc(1, sizeof *slot)) != NULL) {
        atomic_store_explicit(&slot->next, atomic_load_explicit(list, memory_order_relaxed), memory_order_relaxed);
        atomic_store_explicit(list, slot, memory_order_release);
    }
    if (slot) {
        slot->next_proc = next_proc;
        slot->present = present;
        slot->destroy = destroy;
        atomic_store_explicit(&slot->key, key, memory_order_release);
    }
    pthread_mutex_unlock(&entries_gate);
    return slot;
}

static PFN_vkVoidFunction forget(struct entry *_Atomic *list, void *key) {
    pthread_mutex_lock(&entries_gate);
    struct entry *kept = find(list, key);
    PFN_vkVoidFunction destroy = kept ? kept->destroy : NULL;
    if (kept) {
        atomic_store_explicit(&kept->key, NULL, memory_order_release);
    }
    pthread_mutex_unlock(&entries_gate);
    return destroy;
}

static VKAPI_ATTR VkResult VKAPI_CALL thermi_QueuePresentKHR(VkQueue queue, const VkPresentInfoKHR *info) {
    struct entry *device = find(&devices, key_of(queue));
    if (!device) {
        // Only a queue of a device destroyed meanwhile, which Vulkan forbids, finds none.
        return VK_ERROR_DEVICE_LOST;
    }
    frames_count();
    return ((PFN_vkQueuePresentKHR)device->present)(queue, info);
}

static VKAPI_ATTR void VKAPI_CALL thermi_DestroyDevice(VkDevice handle, const VkAllocationCallbacks *allocator) {
    frames_flush();
    PFN_vkDestroyDevice destroy = (PFN_vkDestroyDevice)forget(&devices, key_of(handle));
    if (destroy) {
        destroy(handle, allocator);
    }
}

static VKAPI_ATTR void VKAPI_CALL thermi_DestroyInstance(VkInstance handle, const VkAllocationCallbacks *allocator) {
    PFN_vkDestroyInstance destroy = (PFN_vkDestroyInstance)forget(&instances, handle ? key_of(handle) : NULL);
    if (destroy) {
        destroy(handle, allocator);
    }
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
    frames_start();
    pthread_once(&fork_handled, handle_fork);
    VkResult result = create(info, allocator, instance);
    if (result != VK_SUCCESS) {
        return result;
    }
    PFN_vkDestroyInstance destroy = (PFN_vkDestroyInstance)next(*instance, "vkDestroyInstance");
    if (!keep(&instances, key_of(*instance), (PFN_vkVoidFunction)next, NULL, (PFN_vkVoidFunction)destroy)) {
        destroy(*instance, allocator);
        return VK_ERROR_OUT_OF_HOST_MEMORY;
    }
    return VK_SUCCESS;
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
    if (result != VK_SUCCESS) {
        return result;
    }
    PFN_vkDestroyDevice destroy = (PFN_vkDestroyDevice)next(*handle, "vkDestroyDevice");
    if (!keep(&devices, key_of(*handle), (PFN_vkVoidFunction)next, next(*handle, "vkQueuePresentKHR"), (PFN_vkVoidFunction)destroy)) {
        destroy(*handle, allocator);
        return VK_ERROR_OUT_OF_HOST_MEMORY;
    }
    return VK_SUCCESS;
}

EXPORT VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL thermi_GetDeviceProcAddr(VkDevice handle, const char *name);

// A physical device shares its instance's dispatch key, so its lookups go down its instance's chain.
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
    if (strcmp(name, "vkDestroyInstance") == 0) {
        return (PFN_vkVoidFunction)thermi_DestroyInstance;
    }
    struct entry *kept = instance ? find(&instances, key_of(instance)) : NULL;
    return kept ? ((PFN_vkGetInstanceProcAddr)kept->next_proc)(instance, name) : NULL;
}

EXPORT VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL thermi_GetDeviceProcAddr(VkDevice handle, const char *name) {
    if (strcmp(name, "vkGetDeviceProcAddr") == 0) {
        return (PFN_vkVoidFunction)thermi_GetDeviceProcAddr;
    }
    struct entry *kept = handle ? find(&devices, key_of(handle)) : NULL;
    if (!kept) {
        return NULL;
    }
    if (strcmp(name, "vkQueuePresentKHR") == 0) {
        return kept->present ? (PFN_vkVoidFunction)thermi_QueuePresentKHR : NULL;
    }
    if (strcmp(name, "vkDestroyDevice") == 0) {
        return (PFN_vkVoidFunction)thermi_DestroyDevice;
    }
    return ((PFN_vkGetDeviceProcAddr)kept->next_proc)(handle, name);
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
