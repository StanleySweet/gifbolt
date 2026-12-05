Feature: Animation controller base

  Scenario: Play, pause and stop drive the animation context
    Given a controller with the sample GIF loaded
    When I play the controller
    Then the controller is playing
    When I pause the controller
    Then the controller is not playing
    When I play the controller
    And I stop the controller
    Then the controller is not playing

  Scenario: Repeat behavior is forwarded to the context
    Given a controller with the sample GIF loaded
    When I set the controller repeat behavior to "3x"
    Then the controller repeat count is 3

  Scenario: A blank repeat behavior is ignored
    Given a controller with the sample GIF loaded
    When I set the controller repeat behavior to " "
    Then the controller repeat count follows the GIF metadata

  Scenario: The scaling filter hook is a no-op in the base class
    Given a controller with the sample GIF loaded
    When I set the controller scaling filter to Lanczos
    Then the controller is not playing

  Scenario: Without a player nothing happens
    Given a controller without a player
    When I play the controller
    And I pause the controller
    And I stop the controller
    And I set the controller repeat behavior to "3x"
    Then the controller repeat count is 1

  Scenario: Dispose releases the context
    Given a controller with the sample GIF loaded
    When I dispose the controller
    And I play the controller
    Then the controller repeat count is 1
