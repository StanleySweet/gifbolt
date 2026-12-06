Feature: Sharing a parsed GIF between players
  Players loading the same file or bytes share one parsed copy, reference counted:
  disposing one user must not free what another still uses.

  Scenario: Two players on one file share a source
    Given a private copy of the sample GIF
    When player A and player B load it from the path
    Then the source is used by 2 players
    And both players show identical frames

  Scenario: Disposing one user keeps the other working
    Given a private copy of the sample GIF
    And player A and player B load it from the path
    When player A is disposed
    Then the source is used by 1 player
    And player B still decodes every frame like before

  Scenario: The last user frees the source
    Given a private copy of the sample GIF
    And player A and player B load it from the path
    When player A is disposed
    And player B is disposed
    Then the source is no longer registered

  Scenario: The same bytes are shared too
    Given a private copy of the sample GIF
    When player A and player B load its bytes
    Then the source is used by 2 players

  Scenario: Reloading releases the previous source
    Given a private copy of the sample GIF
    And player A and player B load it from the path
    When player A loads the missing file path
    Then the source is used by 1 player
