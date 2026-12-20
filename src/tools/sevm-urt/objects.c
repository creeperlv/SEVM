/* Handles for threads, synchronisation objects and FFI. A handle is
 * generation << 20 | index, so a stale one is recognised. */
#include "urt.h"

#include <stdlib.h>

#define INDEX_BITS 20
#define INDEX_MASK ((1u << INDEX_BITS) - 1)
#define GENERATION_MASK 0x7FFu

int32_t urt_object_add(urt* u, urt_object* o, obj_kind kind)
{
    uint32_t i;
    pal_mutex_lock(u->objects_lock);
    if (!u->free_slot) { /* index 0 is never used */
        uint32_t n = u->slot_count ? u->slot_count * 2 : 32;
        struct urt_slot* p = n > INDEX_MASK + 1 ? NULL : (struct urt_slot*)realloc(u->slots, n * sizeof *p);
        if (!p) {
            pal_mutex_unlock(u->objects_lock);
            return n > INDEX_MASK + 1 ? -U_EAGAIN : -U_ENOMEM;
        }
        for (i = n; i-- > u->slot_count;) {
            p[i].object = NULL;
            p[i].generation = 0;
            p[i].next_free = u->free_slot;
            u->free_slot = i;
        }
        if (!u->slot_count)
            u->free_slot = 1;
        u->slots = p;
        u->slot_count = n;
    }
    i = u->free_slot;
    u->free_slot = u->slots[i].next_free;
    u->slots[i].object = o;
    o->kind = kind;
    o->users = 0;
    o->handle = (int32_t)(u->slots[i].generation << INDEX_BITS | i);
    pal_mutex_unlock(u->objects_lock);
    return o->handle;
}

/* Lock held. */
static urt_object* find(urt* u, uint64_t handle, obj_kind kind)
{
    uint32_t i = (uint32_t)handle & INDEX_MASK;
    urt_object* o = handle <= INT32_MAX && i && i < u->slot_count ? u->slots[i].object : NULL;
    return o && (uint64_t)o->handle == handle && (kind == OBJ_ANY || o->kind == kind) ? o : NULL;
}

urt_object* urt_object_use(urt* u, uint64_t handle, obj_kind kind)
{
    urt_object* o;
    pal_mutex_lock(u->objects_lock);
    o = find(u, handle, kind);
    if (o)
        o->users++;
    pal_mutex_unlock(u->objects_lock);
    return o;
}

void urt_object_done(urt* u, urt_object* o)
{
    pal_mutex_lock(u->objects_lock);
    o->users--;
    pal_mutex_unlock(u->objects_lock);
}

int urt_object_remove(urt* u, uint64_t handle, obj_kind kind, urt_object** out)
{
    urt_object* o;
    int result = 0;
    pal_mutex_lock(u->objects_lock);
    o = find(u, handle, kind);
    if (!o)
        result = -U_EINVAL;
    else if (o->users)
        result = -U_EBUSY;
    else {
        uint32_t i = (uint32_t)handle & INDEX_MASK;
        u->slots[i].object = NULL;
        u->slots[i].generation = (u->slots[i].generation + 1) & GENERATION_MASK;
        u->slots[i].next_free = u->free_slot;
        u->free_slot = i;
        *out = o;
    }
    pal_mutex_unlock(u->objects_lock);
    return result;
}

urt_object* urt_object_any(urt* u)
{
    uint32_t i;
    for (i = 0; i < u->slot_count; i++)
        if (u->slots[i].object)
            return u->slots[i].object;
    return NULL;
}
