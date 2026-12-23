/* The file systems that come with SEVM.Bcl. */
#ifndef SEVM_FS_BUILTIN_H
#define SEVM_FS_BUILTIN_H

#include "pal/pal.h"
#include "sevm_bcl.h"

/* Each of them starts with this. */
typedef struct builtin_fs {
    SEVMBcl_FileSystem table;
    void (*destroy)(struct builtin_fs* fs);
    pal_mutex* lock;
} builtin_fs;

void urt_to_host_stat(SEVMBcl_Stat* out, const pal_stat* s);

#endif
