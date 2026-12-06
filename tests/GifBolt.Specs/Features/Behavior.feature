Feature: Shared behavior helpers

  Scenario: A rooted path is returned unchanged
    When I resolve the source "/does/not/matter.gif"
    Then the resolved source is "/does/not/matter.gif"

  Scenario: A blank source resolves to nothing
    When I resolve the source " "
    Then nothing is resolved

  Scenario: An unknown relative file resolves to nothing
    When I resolve the source "no-such-file-xyz.gif"
    Then nothing is resolved

  Scenario: Applying a loaded controller with autostart plays it
    Given a controller with the sample GIF loaded
    When I apply the loaded settings "3x" with autostart
    Then the controller is playing
    And the controller repeat count is 3
    And the scaling filter is Bilinear

  Scenario: Applying without autostart leaves it stopped
    Given a controller with the sample GIF loaded
    When I apply the loaded settings "Forever" without autostart
    Then the controller is not playing
