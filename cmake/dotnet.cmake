# Builds the C# tools for tests and samples that need SEVM programs.
find_program(DOTNET_EXECUTABLE dotnet)

# sevm_dotnet_tool(<target> <project directory> <assembly name>)
# The assembly is in ${CMAKE_BINARY_DIR}/tools/<target>/. One target builds after
# the other, because they share project dependencies.
set_property(GLOBAL PROPERTY SEVM_LAST_DOTNET_TOOL "")
function(sevm_dotnet_tool target project assembly)
  set(dir ${CMAKE_BINARY_DIR}/tools/${target})
  file(GLOB_RECURSE sources CONFIGURE_DEPENDS ${CMAKE_SOURCE_DIR}/src/tools/*.cs ${CMAKE_SOURCE_DIR}/src/tools/*.csproj)
  list(FILTER sources EXCLUDE REGEX "/(bin|obj)/")
  get_property(previous GLOBAL PROPERTY SEVM_LAST_DOTNET_TOOL)
  add_custom_command(OUTPUT ${dir}/${assembly}
    COMMAND ${CMAKE_COMMAND} -E env --unset=LIB ${DOTNET_EXECUTABLE} build ${project} -c Release -o ${dir} --nologo -v quiet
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

if(DOTNET_EXECUTABLE)
  sevm_dotnet_tool(sevmasm ${CMAKE_SOURCE_DIR}/src/tools/asm/sevmasm.csproj sevmasm.dll)
else()
  message(WARNING "dotnet was not found: tests that need the assembler are left out")
endif()
