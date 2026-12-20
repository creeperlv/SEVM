# Runs COMMAND and compares its output with the file EXPECTED.
execute_process(COMMAND ${COMMAND} OUTPUT_VARIABLE out ERROR_VARIABLE err RESULT_VARIABLE result)
string(REPLACE "\r\n" "\n" out "${out}")
file(READ ${EXPECTED} expected)
string(REPLACE "\r\n" "\n" expected "${expected}")
if(NOT result EQUAL 0 OR NOT out STREQUAL expected OR NOT err STREQUAL "")
  message(FATAL_ERROR "exit ${result}\n--- output\n${out}--- expected\n${expected}--- errors\n${err}")
endif()
