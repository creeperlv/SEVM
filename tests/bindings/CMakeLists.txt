# The C ABI and the bindings.
sevm_c_test(bindings_abi test_abi.c)
add_test(NAME bindings-abi COMMAND bindings_abi)
if(WIN32)
  set(tool ${CMAKE_LINKER})
else()
  set(tool ${CMAKE_NM})
endif()
add_test(NAME bindings-exports COMMAND ${CMAKE_COMMAND} -DLIBRARY=$<TARGET_FILE:sevm> -DTOOL=${tool} -DWINDOWS=${WIN32}
  -P ${CMAKE_CURRENT_SOURCE_DIR}/exports.cmake)

if(DOTNET_EXECUTABLE)
  foreach(name guest helper other)
    sevm_assemble(${CMAKE_CURRENT_BINARY_DIR}/${name}.sevm SOURCES ${CMAKE_CURRENT_SOURCE_DIR}/${name}.sevmasm)
    list(APPEND guests ${CMAKE_CURRENT_BINARY_DIR}/${name}.sevm)
  endforeach()
  add_custom_target(binding_guests ALL DEPENDS ${guests})

  sevm_c_test(bindings_cpp test_cpp.cpp)
  target_link_libraries(bindings_cpp PRIVATE sevm_cpp)
  if(NOT SEVM_GC)
    target_compile_definitions(bindings_cpp PRIVATE SEVM_NO_GC)
  endif()
  add_test(NAME bindings-cpp COMMAND bindings_cpp ${guests})
endif()

add_subdirectory(no_exceptions)
