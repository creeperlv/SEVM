# Builds the native libraries for the NuGet packages on this platform and puts them into
# build/runtimes/<rid>/native and build/runtimes-bcl/<rid>/native. Run it once on every platform of the packages:
#   cmake -P scripts/package-native.cmake
#   wsl -- cmake -P scripts/package-native.cmake
cmake_minimum_required(VERSION 3.24)
get_filename_component(root ${CMAKE_CURRENT_LIST_DIR}/.. ABSOLUTE)
cmake_host_system_information(RESULT arch QUERY OS_PLATFORM)
if(CMAKE_HOST_WIN32 AND arch STREQUAL "AMD64")
  set(rid win-x64)
  set(library bin/Release/sevm.dll)
  set(bcl bin/Release/sevmbcl.dll)
  set(options -A x64)
elseif(CMAKE_HOST_SYSTEM_NAME STREQUAL "Linux" AND arch STREQUAL "x86_64")
  set(rid linux-x64)
  set(library bin/libsevm.so)
  set(bcl bin/libsevmbcl.so)
  set(options -DCMAKE_BUILD_TYPE=Release -DCMAKE_SHARED_LINKER_FLAGS=-s)
else()
  message(FATAL_ERROR "${CMAKE_HOST_SYSTEM_NAME} ${arch} is not a platform of the package yet")
endif()
set(build ${root}/build/package-${rid})
execute_process(COMMAND ${CMAKE_COMMAND} -S ${root} -B ${build} ${options} -DSEVM_BUILD_TESTS=OFF -DSEVM_BUILD_URT=OFF
  COMMAND_ERROR_IS_FATAL ANY)
execute_process(COMMAND ${CMAKE_COMMAND} --build ${build} --config Release --target sevm sevm_bcl COMMAND_ERROR_IS_FATAL ANY)
file(COPY ${build}/${library} DESTINATION ${root}/build/runtimes/${rid}/native)
file(COPY ${build}/${bcl} DESTINATION ${root}/build/runtimes-bcl/${rid}/native)
message(STATUS "build/runtimes/${rid}/native and build/runtimes-bcl/${rid}/native are ready")
