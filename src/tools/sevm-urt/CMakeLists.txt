find_package(Threads REQUIRED)
set(pal ${CMAKE_CURRENT_SOURCE_DIR}/pal/$<IF:$<BOOL:${WIN32}>,win32,posix>)

# SEVM.Bcl: the part that works in the VM of any program.
set(bcl bcl.c dispatch.c vfs.c fs_directory.c fs_memory.c guestmem.c fdtable.c objects.c
  sys_core.c sys_io.c sys_fs.c sys_process.c sys_time.c sys_atomic.c sys_net.c sys_tls.c sys_info.c
  ${pal}/error.c ${pal}/file.c ${pal}/fs.c ${pal}/process.c ${pal}/system.c ${pal}/thread.c ${pal}/net.c ${pal}/tls.c)
add_library(sevm_bcl_static STATIC ${bcl})
target_compile_definitions(sevm_bcl_static PUBLIC SEVMBCL_STATIC)
target_link_libraries(sevm_bcl_static PUBLIC sevm_static)
add_library(sevm_bcl SHARED ${bcl})
target_compile_definitions(sevm_bcl PRIVATE SEVMBCL_BUILD)
target_link_libraries(sevm_bcl PUBLIC sevm)
# The shared library of the VM is next to it.
set_target_properties(sevm_bcl PROPERTIES OUTPUT_NAME sevmbcl
  BUILD_RPATH $<IF:$<PLATFORM_ID:Darwin>,@loader_path,$ORIGIN> BUILD_RPATH_USE_ORIGIN ON
  MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
foreach(lib sevm_bcl_static sevm_bcl)
  target_include_directories(${lib} PUBLIC include PRIVATE ${CMAKE_CURRENT_SOURCE_DIR})
  target_link_libraries(${lib} PRIVATE $<BUILD_INTERFACE:sevm_options> Threads::Threads ${CMAKE_DL_LIBS})
  if(WIN32)
    target_compile_definitions(${lib} PRIVATE UNICODE _UNICODE _WIN32_WINNT=0x0A00 NTDDI_VERSION=0x0A000007)
    target_link_libraries(${lib} PRIVATE ws2_32 secur32 crypt32)
  endif()
endforeach()

if(NOT SEVM_BUILD_URT)
  return()
endif()

# A library, so that tests can use the parts below the syscalls.
add_library(sevm_urt_core STATIC
  host.c sys_thread.c sys_ffi.c ${bcl})
target_include_directories(sevm_urt_core PUBLIC ${CMAKE_CURRENT_SOURCE_DIR} include)
target_compile_definitions(sevm_urt_core PUBLIC SEVMBCL_STATIC)
target_link_libraries(sevm_urt_core PUBLIC sevm_static Threads::Threads ${CMAKE_DL_LIBS}
  PRIVATE sevm_options)
if(WIN32)
  target_compile_definitions(sevm_urt_core PRIVATE UNICODE _UNICODE _WIN32_WINNT=0x0A00 NTDDI_VERSION=0x0A000007)
  target_link_libraries(sevm_urt_core PUBLIC ws2_32 secur32 crypt32)
endif()

if(SEVM_URT_FFI)
  include(${CMAKE_SOURCE_DIR}/cmake/ffi.cmake)
  target_compile_definitions(sevm_urt_core PRIVATE SEVM_URT_FFI)
  target_link_libraries(sevm_urt_core PUBLIC sevm_ffi)
endif()

add_executable(sevm-urt main.c)
target_link_libraries(sevm-urt PRIVATE sevm_urt_core sevm_options)
