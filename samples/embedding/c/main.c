/* Embeds SEVM in a C program. Argument: plugin.sevm */
#include <sevm.h>
#include <stdio.h>
#include <stdlib.h>

/* The guest calls this as `log`. The VM checks that the text is in guest memory. */
static SEVM_Status on_log(SEVMCpu* cpu, uint16_t ns_id, uint16_t fn_id, const uint64_t* args,
                          uint8_t arg_count, uint64_t* ret, void* user)
{
    uint8_t text[256];
    uint32_t length;
    SEVM_Status status;
    (void)ns_id;
    (void)fn_id;
    (void)ret;
    if (arg_count != 2 || args[1] > sizeof text)
        return SEVM_Trap(cpu, SEVM_ERR_INVALID_ARGUMENT, "log: wrong arguments");
    length = (uint32_t)args[1];
    status = SEVM_GetMemValuePtrWrite(cpu, args[0], length, text);
    if (status != SEVM_OK)
        return status;
    printf("%s: %.*s\n", (const char*)user, (int)length, (const char*)text);
    return SEVM_OK;
}

static void* read_file(const char* path, size_t* length)
{
    FILE* f = fopen(path, "rb");
    void* bytes = NULL;
    long size;
    if (f && fseek(f, 0, SEEK_END) == 0 && (size = ftell(f)) > 0 && fseek(f, 0, SEEK_SET) == 0) {
        bytes = malloc((size_t)size);
        if (bytes && fread(bytes, 1, (size_t)size, f) != (size_t)size) {
            free(bytes);
            bytes = NULL;
        }
        *length = (size_t)size;
    }
    if (f)
        fclose(f);
    return bytes;
}

int main(int argc, char** argv)
{
    static char name[] = "plugin";
    SEVM* vm = NULL;
    SEVMCpu* cpu = NULL;
    size_t length = 0;
    void* bytes = argc == 2 ? read_file(argv[1], &length) : NULL;
    uint64_t values;
    uint32_t i;
    int result = 1;

    if (!bytes) {
        fprintf(stderr, "usage: embedding_c plugin.sevm\n");
        return 2;
    }
    if (SEVM_CreateVM(&vm) != SEVM_OK)
        goto done;
    if (SEVM_RegisterNative(vm, "app", "log", on_log, name) != SEVM_OK ||
        SEVM_LoadModule(vm, bytes, length, NULL) != SEVM_OK) {
        fprintf(stderr, "cannot load: %s\n", SEVM_GetLastError(vm));
        goto done;
    }
    if (SEVM_PrepareCall(vm, &cpu) != SEVM_OK)
        goto done;

    /* An array in guest memory. */
    values = SEVM_AllocMem(cpu, 3 * 4);
    if (!values)
        goto done;
    for (i = 0; i < 3; i++)
        SEVM_SetMemValue_int32(cpu, values + i * 4, (int32_t)(i + 1) * 10);

    SEVM_SetRegValue_uint64(cpu, 0, values);
    SEVM_SetRegValue_int32(cpu, 1, 3);
    if (SEVM_Call(cpu, "sum") != SEVM_OK) {
        fprintf(stderr, "sum failed: %s\n", SEVM_GetLastErrorCPU(cpu));
        goto done;
    }
    printf("sum = %d\n", (int)SEVM_GetRegValue_int32(cpu, 0));
    SEVM_FreeMem(cpu, values);

    /* An error of the guest does not harm the host. */
    SEVM_SetRegValue_int32(cpu, 0, 1);
    SEVM_SetRegValue_int32(cpu, 1, 0);
    if (SEVM_Call(cpu, "divide") != SEVM_OK)
        printf("divide failed: %s\n", SEVM_GetLastErrorCPU(cpu));
    result = 0;

done:
    SEVM_DestroyVM_CPU(cpu);
    SEVM_DestroyVM(vm);
    free(bytes);
    return result;
}
