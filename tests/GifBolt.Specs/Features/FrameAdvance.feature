Feature: Advancing frames

  Scenario Outline: Advance one frame
    When I advance from frame <current> of <count> with <repeat> repeats left
    Then the next frame is <next>, complete is <complete> and repeats left is <left>

    Examples:
      | current | count | repeat | next | complete | left |
      | 0       | 3     | 1      | 1    | False    | 1    |
      | 2       | 3     | -1     | 0    | False    | -1   |
      | 2       | 3     | 2      | 0    | False    | 1    |
      | 2       | 3     | 0      | 2    | True     | 0    |
      | 0       | 1     | 0      | 0    | True     | 0    |

  Scenario Outline: The minimum delay is applied
    When I advance a frame with a raw delay of <raw> ms and a minimum of <min> ms
    Then the effective delay is <effective> ms

    Examples:
      | raw | min | effective |
      | 5   | 10  | 10        |
      | 50  | 10  | 50        |
      | 10  | 10  | 10        |

  Scenario: A GIF without frames is rejected
    Then advancing with a frame count of 0 fails
