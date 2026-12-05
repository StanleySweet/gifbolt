Feature: Native C API
  The C API is exercised directly, including entry points the managed wrapper no longer uses.

  Scenario: Create, load and query a decoder
    When I create a decoder through the C API and load the sample GIF
    Then the C API reports the same size and frame count as the managed player
    And the C API returns raw pixel pointers for frame 0
    And the C API reports a frame delay and a background color

  Scenario: Create a decoder with the dummy backend
    Then the C API can create a dummy backend decoder

  Scenario: Unknown backends report an error message
    Then the C API reports a last error after a failed backend

  Scenario: Adaptive cache size follows the C API
    Then the C API computes cache sizes 5 for 13 frames at 0.1 with bounds 5 and 10
    And the C API computes cache sizes 10 for 0 frames at 0.1 with bounds 10 and 20
    And the C API computes cache sizes 3 for 100 frames at 0.0 with bounds 3 and 9
    And the C API computes cache sizes 9 for 100 frames at 0.5 with bounds 3 and 9

  Scenario: Animation context repeat count through the C API
    Then the C API creates a context with repeat count 3 for "3x"

  Scenario: Entry points without a Managed wrapper
    Then the C API advances frames and computes effective delays directly
    And the C API reports the size of a pixel buffer

  Scenario: Null handles are rejected without crashing
    Then every C API call with a null decoder returns a neutral value
