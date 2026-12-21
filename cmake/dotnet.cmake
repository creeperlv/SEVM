# Builds the C# tools for tests and samples that need SEVM programs.
find_program(DOTNET_EXECUTABLE dotnet)

# sevm_dotnet_tool(<target> <project file> <assembly name> [CONFIG Debug] [SOURCES <more source directories>...])
# The assembly is in ${CMAKE_BINARY_DIR}/tools/<target>/. One target builds after
# the other, because they share project dependencies.
set_property(GLOBAL PROPERTY SEVM_LAST_DOTNET_TOOL "")
function(sevm_dotnet_tool target project assembly)
  cmake_parse_arguments(D "" "CONFIG" "SOURCES" ${ARGN})
  if(NOT D_CONFIG)
    set(D_CONFIG Release)
  endif()
  get_filename_component(own ${project} DIRECTORY)
  list(APPEND D_SOURCES ${own})
  list(TRANSFORM D_SOURCES APPEND "/*.cs")
  set(dir ${CMAKE_BINARY_DIR}/tools/${target})
  file(GLOB_RECURSE sources CONFIGURE_DEPENDS ${CMAKE_SOURCE_DIR}/src/tools/*.cs ${CMAKE_SOURCE_DIR}/src/tools/*.csproj
    ${CMAKE_SOURCE_DIR}/src/tools/*.props ${project} ${D_SOURCES})
  list(REMOVE_DUPLICATES sources)
  list(FILTER sources EXCLUDE REGEX "/(bin|obj)/")
  get_property(previous GLOBAL PROPERTY SEVM_LAST_DOTNET_TOOL)
  add_custom_command(OUTPUT ${dir}/${assembly}
    COMMAND ${CMAKE_COMMAND} -E env --unset=LIB ${DOTNET_EXECUTABLE} build ${project} -c ${D_CONFIG} -o ${dir} --nologo -v quiet
      -p:SevmModule=false # sevm_cil translates with the options of each test
    COMMAND ${CMAKE_COMMAND} -E touch ${dir}/${assembly}
    DEPENDS ${sources} ${previous}
    COMMENT "Building ${target}" VERBATIM)
  add_custom_target(${target} DEPENDS ${dir}/${assembly})
  set_property(GLOBAL PROPERTY SEVM_LAST_DOTNET_TOOL ${target})
  set(${target}_DLL ${dir}/${assembly} PARENT_SCOPE)
endfunction()

# sevm_assemble(<output.sevm> SOURCES <in.sevmasm>... [OPTIONS <sevmasm build options>...])
function(sevm_assemble output)
  cmake_parse_arguments(A "" "" "SOURCES;OPTIONS" ${ARGN})
  add_custom_command(OUTPUT ${output}
    COMMAND ${DOTNET_EXECUTABLE} ${sevmasm_DLL} build ${A_SOURCES} -o ${output} ${A_OPTIONS}
    DEPENDS ${A_SOURCES} sevmasm ${sevmasm_DLL}
    COMMENT "Assembling ${output}" VERBATIM)
endfunction()

# sevm_cil(<target> <output.sevm> <project file> [CONFIG Debug] [SOURCES <directories>...] [OPTIONS <sevmciltc options>...])
# Builds a C# project for SEVM and translates it. The name of the assembly is that of the project file.
function(sevm_cil target output project)
  cmake_parse_arguments(C "" "CONFIG" "SOURCES;OPTIONS" ${ARGN})
  get_filename_component(name ${project} NAME_WLE)
  sevm_dotnet_tool(cil_${target} ${project} ${name}.dll CONFIG ${C_CONFIG} SOURCES ${C_SOURCES})
  add_custom_command(OUTPUT ${output}
    COMMAND ${DOTNET_EXECUTABLE} ${sevmciltc_DLL} ${cil_${target}_DLL} -o ${output} ${C_OPTIONS}
    DEPENDS cil_${target} ${cil_${target}_DLL} sevmciltc ${sevmciltc_DLL}
    COMMENT "Translating ${output}" VERBATIM)
  set_property(GLOBAL PROPERTY sevm_cil_${target}_DLL ${cil_${target}_DLL})
  add_custom_target(cil_${target}_sevm ALL DEPENDS ${output})
endfunction()

# sevm_cil_again(<target> <output.sevm> <first> OPTIONS ...)
# Translates the program of sevm_cil(<first> ...) again, with other options.
function(sevm_cil_again target output first)
  cmake_parse_arguments(C "" "" "OPTIONS" ${ARGN})
  get_property(dll GLOBAL PROPERTY sevm_cil_${first}_DLL)
  add_custom_command(OUTPUT ${output}
    COMMAND ${DOTNET_EXECUTABLE} ${sevmciltc_DLL} ${dll} -o ${output} ${C_OPTIONS}
    DEPENDS cil_${first} ${dll} sevmciltc ${sevmciltc_DLL}
    COMMENT "Translating ${output}" VERBATIM)
  add_custom_target(cil_${target}_sevm ALL DEPENDS ${output})
endfunction()

if(DOTNET_EXECUTABLE)
  sevm_dotnet_tool(sevmasm ${CMAKE_SOURCE_DIR}/src/tools/asm/sevmasm.csproj sevmasm.dll)
  sevm_dotnet_tool(sevmciltc ${CMAKE_SOURCE_DIR}/src/tools/sevmciltc/sevmciltc.csproj sevmciltc.dll)
else()
  message(WARNING "dotnet was not found: tests that need the assembler are left out")
endif()

# sevm_js(<target> <output.sevm> <main.js> [OPTIONS <sevmjsc options>...])
# Translates a JavaScript program. The files that it imports have to be in its directory or below.
function(sevm_js target output main)
  cmake_parse_arguments(J "" "" "OPTIONS" ${ARGN})
  get_filename_component(dir ${main} DIRECTORY)
  file(GLOB_RECURSE sources CONFIGURE_DEPENDS ${dir}/*.js)
  add_custom_command(OUTPUT ${output}
    COMMAND ${DOTNET_EXECUTABLE} ${sevmjsc_DLL} ${main} -o ${output} ${J_OPTIONS}
    DEPENDS ${sources} sevmjsc ${sevmjsc_DLL}
    COMMENT "Translating ${output}" VERBATIM)
  add_custom_target(${target} ALL DEPENDS ${output})
endfunction()
