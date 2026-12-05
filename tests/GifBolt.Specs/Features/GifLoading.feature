Feature: Loading a GIF
  A GifPlayer decodes a GIF from a path, bytes or a stream and exposes its size.

  Scenario: Load the sample GIF from a path
    Given a new player
    When I load the sample GIF from its path
    Then the load succeeds
    And the player has at least 1 frame
    And the player has a positive width and height

  Scenario: Load the sample GIF from bytes
    Given a new player
    When I load the sample GIF from bytes
    Then the load succeeds

  Scenario: Load the sample GIF from a stream
    Given a new player
    When I load the sample GIF from a stream
    Then the load succeeds

  Scenario Outline: Reject unusable input
    Given a new player
    When I try to load <input>
    Then the load fails

    Examples:
      | input                |
      | a missing file path  |
      | an empty path        |
      | empty bytes          |
      | null bytes           |
      | random bytes         |
      | a null stream        |

  Scenario: A stream that throws is rejected
    Given a new player
    When I read a stream that throws into the player
    Then the load fails
