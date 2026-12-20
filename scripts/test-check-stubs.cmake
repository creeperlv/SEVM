# Proves that check-stubs.cmake rejects unregistered stubs and stale registry rows.
# Usage: cmake -DTMP=<dir> -P scripts/test-check-stubs.cmake
cmake_minimum_required(VERSION 3.20)
function(check source status expected)
  file(REMOVE_RECURSE "${TMP}")
  file(WRITE "${TMP}/src/a.c" "${source}")
  file(WRITE "${TMP}/STATUS.md" "${status}")
  execute_process(COMMAND ${CMAKE_COMMAND} -DROOT=${TMP} -P ${CMAKE_CURRENT_LIST_DIR}/check-stubs.cmake
    RESULT_VARIABLE result OUTPUT_QUIET ERROR_QUIET)
  if((result EQUAL 0 AND NOT expected) OR (NOT result EQUAL 0 AND expected))
    message(FATAL_ERROR "source '${source}' with status '${status}': expected success ${expected}, got ${result}")
  endif()
endfunction()
check("int x;" "nothing" ON)
check("/* STUB(S-007): x */" "| S-007 | a.c |\n" ON)
check("/* STUB(S-007): x */" "nothing" OFF)
check("int x;" "| S-007 | a.c |\n" OFF)
file(REMOVE_RECURSE "${TMP}")
