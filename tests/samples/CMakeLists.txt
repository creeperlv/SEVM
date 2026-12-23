# The embedding samples: one guest module, three hosts, the same output.
set(embedding ${CMAKE_SOURCE_DIR}/samples/embedding)
add_subdirectory(${embedding} embedding)

# The same samples as a separate project, which adds SEVM with add_subdirectory.
add_test(NAME sample-embedding-project COMMAND ${CMAKE_CTEST_COMMAND}
  --build-and-test ${embedding} ${CMAKE_CURRENT_BINARY_DIR}/project
  --build-generator ${CMAKE_GENERATOR} --build-config Release
  --build-options -DCMAKE_C_COMPILER=${CMAKE_C_COMPILER} -DCMAKE_CXX_COMPILER=${CMAKE_CXX_COMPILER})

if(NOT DOTNET_EXECUTABLE)
  return()
endif()
set(plugin ${CMAKE_CURRENT_BINARY_DIR}/plugin.sevm)
sevm_assemble(${plugin} SOURCES ${embedding}/plugin.sevmasm)
add_custom_target(embedding_plugin ALL DEPENDS ${plugin})

function(sevm_sample_test name)
  add_test(NAME sample-embedding-${name} COMMAND ${CMAKE_COMMAND} "-DCOMMAND=${ARGN};${plugin}"
    -DEXPECTED=${embedding}/expected.txt -P ${CMAKE_CURRENT_SOURCE_DIR}/compare.cmake)
endfunction()
sevm_sample_test(c $<TARGET_FILE:embedding_c>)
sevm_sample_test(cpp $<TARGET_FILE:embedding_cpp>)

if(SEVM_SANITIZE OR SEVM_SANITIZE_THREAD)
  message(STATUS "the samples with a C# host are left out: dotnet cannot load a library that was built with a sanitizer")
  return()
endif()
# The hosts find the native library in their own directory.
function(sevm_native_library target dll)
  get_filename_component(dir ${dll} DIRECTORY)
  add_custom_target(${target}_all ALL
    COMMAND ${CMAKE_COMMAND} -E copy_if_different $<TARGET_FILE:sevm> ${ARGN} ${dir} DEPENDS ${target} sevm)
endfunction()
sevm_dotnet_tool(embedding_csharp ${embedding}/csharp/embedding.csproj embedding.dll SOURCES ${CMAKE_SOURCE_DIR}/src/bindings/csharp)
sevm_native_library(embedding_csharp ${embedding_csharp_DLL})
sevm_sample_test(csharp ${DOTNET_EXECUTABLE} ${embedding_csharp_DLL})

# The stdio sample: a C# host with its own syscalls, and C# programs that use them.
set(stdio ${CMAKE_SOURCE_DIR}/samples/stdio)
sevm_dotnet_tool(stdio_host ${stdio}/host/host.csproj host.dll SOURCES ${CMAKE_SOURCE_DIR}/src/bindings/csharp)
sevm_native_library(stdio_host ${stdio_host_DLL})
foreach(program ${stdio}/hello/hello ${stdio}/echo/echo ${CMAKE_CURRENT_SOURCE_DIR}/stdio_files/stdio_files)
  get_filename_component(name ${program} NAME)
  get_filename_component(dir ${program} DIRECTORY)
  string(REGEX REPLACE "^stdio_" "" name ${name})
  set(output ${CMAKE_CURRENT_BINARY_DIR}/stdio_${name}.sevm)
  sevm_cil(stdio_${name} ${output} ${program}.csproj SOURCES ${stdio}/libc)
  # run.cmake starts a program with options and the module: here dotnet with the host.
  add_test(NAME sample-stdio-${name} COMMAND ${CMAKE_COMMAND} -DURT=${DOTNET_EXECUTABLE} -DNO_OPTIONS=1
    -Doptions=${stdio_host_DLL} -DSOURCE=${dir}/Program.cs -DPROGRAM=${output}
    -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/stdio_${name} -P ${CMAKE_SOURCE_DIR}/tests/urt/run.cmake)
endforeach()

# The files sample: a C# host with the .NET library and its own file systems. It also runs the program of tests/bcl.
if(TARGET sevm_bcl)
  set(files ${CMAKE_SOURCE_DIR}/samples/files)
  sevm_dotnet_tool(files_host ${files}/host/host.csproj host.dll SOURCES ${CMAKE_SOURCE_DIR}/src/bindings/csharp)
  sevm_native_library(files_host ${files_host_DLL} $<TARGET_FILE:sevm_bcl>)
  add_dependencies(files_host_all sevm_bcl)
  set(output ${CMAKE_CURRENT_BINARY_DIR}/files_visits.sevm)
  sevm_cil(files_visits ${output} ${files}/visits/visits.csproj)
  function(files_test name source program)
    add_test(NAME ${name} COMMAND ${CMAKE_COMMAND} -DURT=${DOTNET_EXECUTABLE} -DNO_OPTIONS=1
      "-Doptions=${files_host_DLL}|--instance|.|--packed|../${name}-packed" -DSOURCE=${source} -DPROGRAM=${program}
      -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/${name} -P ${CMAKE_SOURCE_DIR}/tests/urt/run.cmake)
  endfunction()
  files_test(sample-files ${files}/visits/Program.cs ${output})
  files_test(bcl-guest-csharp ${CMAKE_SOURCE_DIR}/tests/bcl/guest/Program.cs ${CMAKE_BINARY_DIR}/tests/bcl/guest.sevm)
endif()

# The stdio sample in JavaScript. The programs are next to jsrt.sevm, where the host looks for modules.
if(TARGET sevmjsc)
  foreach(name hello echo)
    set(source ${stdio}/javascript/${name}.js)
    set(output ${CMAKE_BINARY_DIR}/tests/js/normal/stdio_${name}.sevm)
    sevm_js(stdio_js_${name} ${output} ${source})
    add_test(NAME sample-stdio-js-${name} COMMAND ${CMAKE_COMMAND} -DURT=${DOTNET_EXECUTABLE} -DNO_OPTIONS=1
      -Doptions=${stdio_host_DLL} -DSOURCE=${source} -DPROGRAM=${output}
      -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/stdio_js_${name} -P ${CMAKE_SOURCE_DIR}/tests/urt/run.cmake)
  endforeach()
endif()
