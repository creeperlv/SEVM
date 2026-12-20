find_package(Threads REQUIRED)
set(pal ${CMAKE_CURRENT_SOURCE_DIR}/pal/$<IF:$<BOOL:${WIN32}>,win32,posix>)

# A library, so that tests can use the parts below the syscalls.
add_library(sevm_urt_core STATIC
  host.c guestmem.c fdtable.c objects.c
  sys_core.c sys_io.c sys_fs.c sys_process.c sys_time.c sys_thread.c sys_atomic.c sys_net.c sys_info.c
  ${pal}/error.c ${pal}/file.c ${pal}/fs.c ${pal}/process.c ${pal}/system.c ${pal}/thread.c ${pal}/net.c)
target_include_directories(sevm_urt_core PUBLIC ${CMAKE_CURRENT_SOURCE_DIR})
target_link_libraries(sevm_urt_core PUBLIC sevm_static Threads::Threads ${CMAKE_DL_LIBS}
  PRIVATE sevm_options)
if(WIN32)
  target_compile_definitions(sevm_urt_core PRIVATE UNICODE _UNICODE _WIN32_WINNT=0x0A00 NTDDI_VERSION=0x0A000007)
  target_link_libraries(sevm_urt_core PUBLIC ws2_32)
endif()

add_executable(sevm-urt main.c)
target_link_libraries(sevm-urt PRIVATE sevm_urt_core sevm_options)
