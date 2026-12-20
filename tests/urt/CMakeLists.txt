if(NOT TARGET sevm-urt)
  return()
endif()
set(std ${CMAKE_SOURCE_DIR}/src/tools/sevm-urt/guest/std.sevmasm)

if(DOTNET_EXECUTABLE)
  # Programs in SEVM assembly; run.cmake describes their comments.
  file(GLOB programs CONFIGURE_DEPENDS programs/*.sevmasm)
  set(outputs "")
  foreach(source IN LISTS programs)
    get_filename_component(name ${source} NAME_WE)
    set(output ${CMAKE_CURRENT_BINARY_DIR}/${name}.sevm)
    sevm_assemble(${output} SOURCES ${source} ${std})
    list(APPEND outputs ${output})
    add_test(NAME urt-${name} COMMAND ${CMAKE_COMMAND} -DURT=$<TARGET_FILE:sevm-urt> -DSOURCE=${source}
      -DPROGRAM=${output} -DDIR=${CMAKE_CURRENT_BINARY_DIR}/run/${name} -P ${CMAKE_CURRENT_SOURCE_DIR}/run.cmake)
    set_tests_properties(urt-${name} PROPERTIES SKIP_REGULAR_EXPRESSION "^SKIPPED")
  endforeach()
  add_custom_target(urt_programs ALL DEPENDS ${outputs})
endif()

# Every syscall, called by guest code inside of a C test.
function(sevm_urt_test name)
  sevm_c_test(urt_test_${name} test_${name}.c)
  target_link_libraries(urt_test_${name} PRIVATE sevm_urt_core)
  set(dir ${CMAKE_CURRENT_BINARY_DIR}/run/test_${name})
  add_test(NAME urt-test-${name} COMMAND ${CMAKE_COMMAND} -DTEST=$<TARGET_FILE:urt_test_${name}> -DDIR=${dir}
    -DURT=$<TARGET_FILE:sevm-urt> -P ${CMAKE_CURRENT_SOURCE_DIR}/run_test.cmake)
endfunction()
foreach(test errors files system net)
  sevm_urt_test(${test})
endforeach()
