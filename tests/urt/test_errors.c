/* The mapping of operating system errors to portable numbers. */
#include "sevm_test.h"
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#else
#include <errno.h>
#endif
#include "pal/pal.h"

int main(void)
{
#ifdef _WIN32
    static const int map[][2] = {
        { ERROR_FILE_NOT_FOUND, U_ENOENT }, { ERROR_PATH_NOT_FOUND, U_ENOENT }, { ERROR_ACCESS_DENIED, U_EACCES },
        { ERROR_SHARING_VIOLATION, U_EBUSY }, { ERROR_ALREADY_EXISTS, U_EEXIST }, { ERROR_FILE_EXISTS, U_EEXIST },
        { ERROR_DIR_NOT_EMPTY, U_ENOTEMPTY }, { ERROR_NOT_SAME_DEVICE, U_EXDEV }, { ERROR_DISK_FULL, U_ENOSPC },
        { ERROR_BROKEN_PIPE, U_EPIPE }, { ERROR_PRIVILEGE_NOT_HELD, U_EPERM }, { ERROR_INVALID_HANDLE, U_EBADF },
        { ERROR_NOT_ENOUGH_MEMORY, U_ENOMEM }, { ERROR_INVALID_PARAMETER, U_EINVAL }, { ERROR_BAD_EXE_FORMAT, U_ENOEXEC },
        { WSAEWOULDBLOCK, U_EAGAIN }, { WSAECONNREFUSED, U_ECONNREFUSED }, { WSAEADDRINUSE, U_EADDRINUSE },
        { WSAENOTCONN, U_ENOTCONN }, { WSAECONNRESET, U_ECONNRESET }, { WSAHOST_NOT_FOUND, U_ENOENT }
    };
#else
    static const int map[][2] = {
        { ENOENT, 2 }, { EINTR, 4 }, { EAGAIN, 11 }, { EACCES, 13 }, { EEXIST, 17 }, { EINVAL, 22 }, { EPIPE, 32 },
        { EDEADLK, 35 }, { ENAMETOOLONG, 36 }, { ENOSYS, 38 }, { ENOTEMPTY, 39 }, { ELOOP, 40 }, { EOVERFLOW, 75 },
        { ENOTSOCK, 88 }, { EOPNOTSUPP, 95 }, { EADDRINUSE, 98 }, { ECONNRESET, 104 }, { ENOTCONN, 107 },
        { ETIMEDOUT, 110 }, { ECONNREFUSED, 111 }, { EINPROGRESS, 115 }, { EILSEQ, 22 }
    };
#endif
    size_t i;
    for (i = 0; i < sizeof map / sizeof map[0]; i++)
        CHECK_EQ(pal_map_error(map[i][0]), -map[i][1]);
    CHECK_EQ(pal_map_error(987654), -U_EIO); /* unknown */
    return TEST_RESULT();
}
