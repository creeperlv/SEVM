# Runs a test program in an empty directory.
file(REMOVE_RECURSE ${DIR})
file(MAKE_DIRECTORY ${DIR})
execute_process(COMMAND ${TEST} ${URT} WORKING_DIRECTORY ${DIR} RESULT_VARIABLE result TIMEOUT 120)
if(NOT "${result}" STREQUAL "0")
  message(FATAL_ERROR "exit code ${result}")
endif()
