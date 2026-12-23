find_package(Threads REQUIRED)
set(SEVM_VECTORS ${CMAKE_SOURCE_DIR}/tests/vectors)
if(NOT SEVM_SCHEDULER) # leaves out the tests that need it
  add_compile_definitions(SEVM_NO_SCHEDULER)
endif()

function(sevm_c_test name)
  add_executable(${name} ${ARGN})
  target_include_directories(${name} PRIVATE ${CMAKE_SOURCE_DIR}/tests/support)
  target_link_libraries(${name} PRIVATE sevm_static sevm_options Threads::Threads)
  target_compile_definitions(${name} PRIVATE SEVM_VECTORS="${SEVM_VECTORS}")
endfunction()

add_subdirectory(vm)
foreach(dir asm urt bcl gc cil js bindings samples)
  if(EXISTS ${CMAKE_CURRENT_SOURCE_DIR}/${dir}/CMakeLists.txt)
    add_subdirectory(${dir})
  endif()
endforeach()
