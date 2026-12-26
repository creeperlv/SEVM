/* 0x0009 info */
#include "urt.h"

#include <string.h>

static int64_t sys_os(urt_call* c) { (void)c; return pal_os(); }
static int64_t sys_arch(urt_call* c) { (void)c; return pal_arch(); }
static int64_t sys_cpu_count(urt_call* c) { (void)c; return pal_cpu_count(); }
static int64_t sys_page_size(urt_call* c) { (void)c; return pal_page_size(); }
static int64_t sys_total_memory(urt_call* c) { (void)c; return pal_total_memory(); }

static int64_t sys_os_version(urt_call* c)
{
    pal_text t = { NULL, 0 };
    return urt_out_text(c, 0, pal_os_version(&t), &t);
}

static int64_t sys_urt_version(urt_call* c)
{
    return urt_out_string(c, 0, c->u->version, strlen(c->u->version));
}

static int64_t sys_slot_count(urt_call* c)
{
    return SEVM_GetMemSlotCount(c->cpu);
}

static int64_t sys_stack_size(urt_call* c)
{
    return SEVM_GetMemSize(c->cpu, SEVM_MAKE_PTR(SEVM_SLOT_STACK, 0));
}

/* 0: none, 1: of the system, 2: emulated */
static int64_t sys_threads(urt_call* c)
{
    if (c->u->embedded)
        return c->u->features & SEVMBCL_EMULATED_THREADS ? 2 : 0;
    return c->u->options.emulate_threads ? 2 : 1;
}

const urt_syscall urt_info_calls[] = {
    { 9, 0x01, 0, "info.os", sys_os },
    { 9, 0x02, 0, "info.arch", sys_arch },
    { 9, 0x03, 0, "info.cpu_count", sys_cpu_count },
    { 9, 0x04, 0, "info.page_size", sys_page_size },
    { 9, 0x05, 0, "info.total_memory", sys_total_memory },
    { 9, 0x06, 2, "info.os_version", sys_os_version },
    { 9, 0x07, 2, "info.urt_version", sys_urt_version },
    { 9, 0x08, 0, "info.slot_count", sys_slot_count },
    { 9, 0x09, 0, "info.stack_size", sys_stack_size },
    { 9, 0x0A, 0, "info.threads", sys_threads },
    { 0, 0, 0, NULL, NULL }
};
