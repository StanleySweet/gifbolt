Feature: Repeat behavior strings

  Scenario Outline: Compute a repeat count
    When I compute the repeat count of "<text>" for the sample GIF
    Then the repeat count is <looping> when the GIF loops and <notLooping> when it does not

    Examples:
      | text    | looping | notLooping |
      | Forever | -1      | -1         |
      | forever | -1      | -1         |
      | 3x      | 3       | 3          |
      | 3X      | 3       | 3          |
      | 0x      | -1      | 1          |
      |         | -1      | 1          |
      | banana  | -1      | 1          |
      | -2x     | -1      | 1          |
      | abcx    | -1      | 1          |

  Scenario: A null repeat string uses the GIF metadata
    When I compute the repeat count of null for the sample GIF
    Then the repeat count is -1 when the GIF loops and 1 when it does not
