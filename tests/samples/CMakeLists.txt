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
  message(STATUS "sample-embedding-csharp is left out: dotnet cannot load a library that was built with a sanitizer")
  return()
endif()
sevm_dotnet_tool(embedding_csharp ${embedding}/csharp/embedding.csproj embedding.dll SOURCES ${CMAKE_SOURCE_DIR}/src/bindings/csharp)
add_custom_target(embedding_csharp_all ALL DEPENDS embedding_csharp)
sevm_sample_test(csharp ${DOTNET_EXECUTABLE} ${embedding_csharp_DLL})
if(WIN32)
  set_property(TEST sample-embedding-csharp PROPERTY ENVIRONMENT_MODIFICATION "PATH=path_list_prepend:$<TARGET_FILE_DIR:sevm>")
else()
  set_property(TEST sample-embedding-csharp PROPERTY ENVIRONMENT_MODIFICATION "LD_LIBRARY_PATH=path_list_prepend:$<TARGET_FILE_DIR:sevm>")
endif()
