# JavaScript programs, translated by sevmjsc and compared with the output that Node.js gave.
if(NOT TARGET sevm-urt OR NOT DOTNET_EXECUTABLE OR NOT SEVM_GC)
  return()
endif()
set(out ${CMAKE_CURRENT_BINARY_DIR})
set(tools ${CMAKE_SOURCE_DIR}/src/tools)

sevm_dotnet_tool(sevmjsc ${tools}/sevmjsc/sevmjsc.csproj sevmjsc.dll)
set(sevmjsc_DLL ${sevmjsc_DLL} CACHE INTERNAL "")
file(MAKE_DIRECTORY ${out}/normal ${out}/stress)
sevm_cil(jsrt ${out}/normal/jsrt.sevm ${tools}/jsrt/jsrt.csproj OPTIONS --name jsrt --gc)
sevm_cil(jsrt_urt ${out}/normal/jsrt-urt.sevm ${tools}/jsrt-urt/jsrt-urt.csproj OPTIONS --name jsrt-urt --gc)
# A collection at every allocation, for the programs as well.
sevm_cil_again(jsrt_stress ${out}/stress/jsrt.sevm jsrt OPTIONS --name jsrt --gc-stress)
sevm_cil_again(jsrt_urt_stress ${out}/stress/jsrt-urt.sevm jsrt_urt OPTIONS --name jsrt-urt --gc)

file(GLOB programs CONFIGURE_DEPENDS ${CMAKE_CURRENT_SOURCE_DIR}/programs/*.js)
foreach(source IN LISTS programs)
  get_filename_component(name ${source} NAME_WE)
  add_test(NAME js-${name} COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DSEVMJSC=${sevmjsc_DLL} -DURT=$<TARGET_FILE:sevm-urt>
    -DSOURCE=${source} -DLIBS=${out} -DDIR=${out}/run/${name} -P ${CMAKE_CURRENT_SOURCE_DIR}/run.cmake)
endforeach()

# The sample, as a part of dotnet build.
add_test(NAME js-msbuild COMMAND ${CMAKE_COMMAND} -DDOTNET=${DOTNET_EXECUTABLE} -DROOT=${CMAKE_SOURCE_DIR}
  -DURT=$<TARGET_FILE:sevm-urt> -DDIR=${out}/msbuild -P ${CMAKE_CURRENT_SOURCE_DIR}/msbuild.cmake)
set_tests_properties(js-msbuild PROPERTIES RESOURCE_LOCK sevmciltc) # builds the tools

# The recorded output is still that of Node.js, if this machine has it.
find_program(NODE_EXECUTABLE node)
if(NODE_EXECUTABLE)
  add_test(NAME js-node COMMAND ${NODE_EXECUTABLE} ${CMAKE_SOURCE_DIR}/scripts/record-js.js --check)
endif()
