# The garbage collector for guests, sevmgc.
if(NOT DOTNET_EXECUTABLE)
  return()
endif()
file(MAKE_DIRECTORY ${CMAKE_BINARY_DIR}/tools/modules)
set(sevmgc ${CMAKE_BINARY_DIR}/tools/modules/sevmgc.sevm)
sevm_cil(sevmgc ${sevmgc} ${CMAKE_SOURCE_DIR}/src/tools/sevmgc/sevmgc.csproj)
sevm_c_test(gc_test_collector test_collector.c)
add_test(NAME gc-collector COMMAND gc_test_collector ${sevmgc})
