cmake_minimum_required(VERSION 3.24)
project(SEVM VERSION 0.1.0 LANGUAGES C CXX)

# A project that adds SEVM with add_subdirectory gets only the libraries.
option(SEVM_BUILD_TESTS "Build the C and C++ tests" ${PROJECT_IS_TOP_LEVEL})
option(SEVM_BUILD_URT "Build sevm-urt" ${PROJECT_IS_TOP_LEVEL})
option(SEVM_BUILD_BCL "Build SEVM.Bcl, which gives .NET programs files and more in any host" ON)
option(SEVM_URT_FFI "Build sevm-urt with FFI support (needs libffi)" ON)
option(SEVM_GC "Build the VM with its garbage collector, which hosts can turn on" ON)
option(SEVM_SCHEDULER "Build the VM with emulated threads, which hosts can turn on" ON)
option(SEVM_SANITIZE "Build with AddressSanitizer and UndefinedBehaviorSanitizer" OFF)
option(SEVM_SANITIZE_THREAD "Build with ThreadSanitizer" OFF)
option(SEVM_FUZZ "Build the libFuzzer targets (Clang)" OFF)

set(CMAKE_C_STANDARD 99)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_C_EXTENSIONS OFF)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_C_VISIBILITY_PRESET hidden)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
if(NOT CMAKE_BUILD_TYPE AND NOT CMAKE_CONFIGURATION_TYPES)
  set(CMAKE_BUILD_TYPE Release)
endif()
if(PROJECT_IS_TOP_LEVEL)
  set(CMAKE_RUNTIME_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin)
  set(CMAKE_LIBRARY_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin)
endif()

add_library(sevm_options INTERFACE)
if(MSVC)
  target_compile_options(sevm_options INTERFACE /W4 /WX /utf-8)
  target_compile_definitions(sevm_options INTERFACE _CRT_SECURE_NO_WARNINGS)
else()
  target_compile_options(sevm_options INTERFACE -Wall -Wextra -Wpedantic -Wconversion -Werror)
  if(CMAKE_SYSTEM_PROCESSOR MATCHES "^(i.86|x86)$" OR (CMAKE_SIZEOF_VOID_P EQUAL 4 AND CMAKE_SYSTEM_PROCESSOR MATCHES "x86_64"))
    target_compile_options(sevm_options INTERFACE -msse2 -mfpmath=sse)
  endif()
endif()
if(SEVM_SANITIZE)
  add_compile_options(-fsanitize=address,undefined -fno-sanitize-recover=all -g)
  add_link_options(-fsanitize=address,undefined)
endif()
if(SEVM_SANITIZE_THREAD)
  add_compile_options(-fsanitize=thread -g)
  add_link_options(-fsanitize=thread)
endif()
if(SEVM_FUZZ)
  add_compile_options(-fsanitize=fuzzer-no-link)
endif()

set(SEVM_SOURCES
  src/SEVM/source/vm.c
  src/SEVM/source/memory.c
  src/SEVM/source/loader.c
  src/SEVM/source/ops_math.c
  src/SEVM/source/interp.c
  src/SEVM/source/exceptions.c
  src/SEVM/source/gc.c
  src/SEVM/source/sched.c
  src/SEVM/source/api.c)

add_library(sevm_static STATIC ${SEVM_SOURCES})
target_compile_definitions(sevm_static PUBLIC SEVM_STATIC)
add_library(sevm SHARED ${SEVM_SOURCES})
target_compile_definitions(sevm PRIVATE SEVM_BUILD)
# Programs can use the DLL without the runtime of Visual C++.
set_property(TARGET sevm PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
foreach(lib sevm_static sevm)
  target_include_directories(${lib} PUBLIC src/SEVM/include)
  if(NOT SEVM_GC)
    target_compile_definitions(${lib} PRIVATE SEVM_NO_GC)
  endif()
  if(NOT SEVM_SCHEDULER)
    target_compile_definitions(${lib} PRIVATE SEVM_NO_SCHEDULER)
  endif()
  target_link_libraries(${lib} PRIVATE $<BUILD_INTERFACE:sevm_options>)
  if(NOT MSVC)
    target_link_libraries(${lib} PUBLIC m)
  endif()
endforeach()

# The C++ wrapper. Link it together with sevm or sevm_static.
add_library(sevm_cpp INTERFACE)
target_include_directories(sevm_cpp INTERFACE src/bindings/cpp/include src/SEVM/include)
target_compile_features(sevm_cpp INTERFACE cxx_std_17)

if(SEVM_BUILD_TESTS)
  include(cmake/dotnet.cmake)
endif()

if(SEVM_BUILD_URT OR SEVM_BUILD_BCL)
  add_subdirectory(src/tools/sevm-urt)
endif()

if(SEVM_BUILD_TESTS)
  enable_testing()
  add_test(NAME check-stubs
    COMMAND ${CMAKE_COMMAND} -P ${CMAKE_SOURCE_DIR}/scripts/check-stubs.cmake)
  add_test(NAME check-stubs-detects-errors
    COMMAND ${CMAKE_COMMAND} -DTMP=${CMAKE_BINARY_DIR}/check-stubs-test
      -P ${CMAKE_SOURCE_DIR}/scripts/test-check-stubs.cmake)
  add_subdirectory(tests)
endif()
